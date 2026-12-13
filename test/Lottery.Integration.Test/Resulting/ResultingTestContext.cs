using Lottery.Common.Models;
using Lottery.DB.Context;
using Lottery.DB.Extensions;
using Lottery.Integration.Test.Abstractions;
using Lottery.Integration.Test.Data;
using Lottery.Resulting;
using Lottery.Resulting.Options;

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
    /// Runs a single iteration of the <c>ResultWorker</c> loop: find the games to result, then
    /// result each one with no manual numbers.
    ///
    /// Unlike the worker, failures are returned rather than thrown, so tests can assert on them.
    /// </summary>
    public Task<List<(Guid GameId, Result<GameEntity> Result)>> RunWorkerIterationAsync()
        => WithResultService(async service =>
        {
            var results = new List<(Guid GameId, Result<GameEntity> Result)>();
            foreach (var game in await service.GetGamesToResult())
            {
                results.Add((game.Id, await service.ResultGame(game, [])));
            }
            return results;
        });

    /// <summary>
    /// Disposes of the services and deletes all data from the test database.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        await TestDatabase.ResetAsync(_connectionString);
    }
}
