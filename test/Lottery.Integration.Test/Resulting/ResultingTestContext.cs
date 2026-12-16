using Lottery.Common.Models;
using Lottery.DB.Context;
using Lottery.DB.Extensions;
using Lottery.Integration.Test.Abstractions;
using Lottery.Integration.Test.Data;
using Lottery.Resulting;
using Lottery.Resulting.DependencyInjection;
using Lottery.Resulting.Options;
using Lottery.Resulting.ProvablyFair;
using Lottery.Resulting.ProvablyFair.Beacon;
using Lottery.Resulting.ProvablyFair.Encryption;
using Lottery.Test.Common;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using GameEntity = Lottery.DB.Entities.Dbo.Game;

namespace Lottery.Integration.Test.Resulting;

/// <summary>
/// Provides each resulting test case with its own services, wired up the same way as the
/// <c>Lottery.ResultService</c> worker, against the shared test database.
///
/// No API host is involved; <see cref="ResultService"/> is the entry point.
/// </summary>
public sealed class ResultingTestContext : IAsyncDisposable
{
    private readonly ServiceProvider _services;
    private readonly string _connectionString;

    /// <summary>
    /// The time provider used by the resulting services. Change <see cref="FakeTimeProvider.UtcNow"/>
    /// to move time forward between arranging and resulting.
    /// </summary>
    public FakeTimeProvider TimeProvider { get; }

    /// <summary>
    /// The options passed to <see cref="ResultService"/>. This is the live instance, so changes made
    /// by a test (e.g. enabling <see cref="ResultServiceOptions.AllowManualResulting"/>) apply to
    /// any later calls.
    /// </summary>
    public ResultServiceOptions Options { get; }

    /// <summary>
    /// The beacon client used by the drawer, in place of drand. Set what it returns before resulting.
    /// By default every round is available, with real round 1000000's randomness and signature.
    /// </summary>
    public StubBeaconClient Beacon { get; } = new();

    private ResultingTestContext(string connectionString, FakeTimeProvider timeProvider, ResultServiceOptions options)
    {
        _connectionString = connectionString;
        TimeProvider = timeProvider;
        Options = options;

        // Mirrors the registrations in Lottery.ResultService/Program.cs
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<LotteryDBContext>(o => o.UseNpgsql(connectionString, n => n.MapLotteryEnums()));
        services.AddScoped<ResultRepository>();
        services.AddScoped<ResultService>();
        services.AddSingleton<TimeProvider>(timeProvider);
        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(options));
        // The private key matching the public key games are created with (see GameBuilder.WithDraw).
        services.AddSingleton(_ => new SeedDecryptor(TestSeedKeys.CreatePrivateKey()));
        services.AddSingleton<IBeaconClient<DrandBeacon>>(Beacon);
        services.AddAutomatedResultService();

        _services = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true,
        });
    }

    public static async Task<ResultingTestContext> CreateAsync(
        string connectionString,
        FakeTimeProvider? timeProvider = null,
        ResultServiceOptions? options = null)
    {
        var context = new ResultingTestContext(connectionString, timeProvider ?? new(), options ?? new());
        await TestDatabase.SeedCoreDataAsync(connectionString);
        return context;
    }

    /// <summary>
    /// Creates a standalone DB context, independent of the one used by <see cref="ResultService"/>.
    ///
    /// Use a separate context for arranging and for asserting, so that EF's change tracker
    /// can't mask what was actually loaded from or saved to the database.
    /// </summary>
    public LotteryDBContext CreateDbContext() => TestDatabase.CreateDbContext(_connectionString);

    /// <summary>
    /// Runs an action against a <see cref="ResultService"/> in its own DI scope (and therefore its
    /// own DB context), the same way the worker creates a scope for each iteration.
    /// </summary>
    public async Task<T> WithResultService<T>(Func<ResultService, Task<T>> action)
    {
        await using var scope = _services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<ResultService>());
    }

    /// <summary>
    /// Runs an action against an <see cref="AutomatedResultService"/> in its own DI scope, as the worker does.
    /// </summary>
    public async Task<T> WithAutomatedResultService<T>(Func<AutomatedResultService, Task<T>> action)
    {
        await using var scope = _services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AutomatedResultService>());
    }

    /// <summary>
    /// Runs a single iteration of the <c>ResultWorker</c> loop, the same way the worker does: check the draw inputs of
    /// the games due a check, then find the ids of the games to result, and result each one with
    /// <see cref="AutomatedResultService"/>, each in its own scope.
    ///
    /// Unlike the worker, outcomes are returned rather than logged, so tests can assert on them. Games that are no
    /// longer due a check, or ready, when loaded are left out, as the worker ignores them.
    /// </summary>
    public async Task<List<(Guid GameId, AutomatedResult Result)>> RunWorkerIterationAsync(CancellationToken cancellationToken = default)
        => (await RunWorkerIterationWithChecksAsync(cancellationToken)).Results;

    /// <inheritdoc cref="RunWorkerIterationAsync"/>
    public async Task<(List<(Guid GameId, InputsCheckResult Result)> Checks, List<(Guid GameId, AutomatedResult Result)> Results)>
        RunWorkerIterationWithChecksAsync(CancellationToken cancellationToken = default)
    {
        var checks = new List<(Guid GameId, InputsCheckResult Result)>();
        foreach (var gameId in await WithAutomatedResultService(service => service.GetGameIdsToCheck()))
        {
            var check = await WithAutomatedResultService(service => service.CheckGameInputsAsync(gameId));
            if (check is not InputsCheckResult.NoLongerDue) checks.Add((gameId, check));
        }

        return (checks, await ResultGamesAsync(cancellationToken));
    }

    private async Task<List<(Guid GameId, AutomatedResult Result)>> ResultGamesAsync(CancellationToken cancellationToken)
    {
        var gameIds = await WithAutomatedResultService(service => service.GetGameIdsToResult());

        var results = new List<(Guid GameId, AutomatedResult Result)>();
        foreach (var gameId in gameIds)
        {
            var result = await WithAutomatedResultService(service => service.ResultGameAsync(gameId, cancellationToken));
            if (result is not AutomatedResult.NoLongerReady) results.Add((gameId, result));
        }
        return results;
    }

    /// <summary>
    /// Disposes of the services and deletes all data from the test database.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        await TestDatabase.ResetAsync(_connectionString);
    }
}
