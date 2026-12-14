using System.Text.Json;

using Lottery.Common.Models;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Lottery.ResultService;

using ResultingService = Resulting.ResultService;

/// <summary>
/// Periodically results every game that is ready to be resulted.
///
/// Failures are logged and never stop the worker: a game that fails is retried on the next iteration,
/// and doesn't affect other games.
/// </summary>
public partial class ResultWorker(IServiceScopeFactory scopeFactory, ILogger<ResultWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    #region Generated Logs
    [LoggerMessage(Level = LogLevel.Error, Message = "Unable to find games to result")]
    private partial void LogFindGamesFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Resulting failed for game {gameId}: {errors}")]
    private partial void LogResultingFailed(Guid gameId, string errors);

    [LoggerMessage(Level = LogLevel.Error, Message = "Resulting failed for game {gameId}")]
    private partial void LogResultingException(Exception exception, Guid gameId);
    #endregion

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);

        // Run straight away, then once per interval
        do
        {
            await ResultGamesAsync(stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task ResultGamesAsync(CancellationToken stoppingToken)
    {
        List<Guid> gameIds;
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            gameIds = await scope.ServiceProvider.GetRequiredService<ResultingService>().GetGameIdsToResult();
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            LogFindGamesFailed(ex);
            return;
        }

        foreach (var gameId in gameIds)
        {
            stoppingToken.ThrowIfCancellationRequested();
            await ResultGameAsync(gameId, stoppingToken);
        }
    }

    /// <summary>
    /// Results a single game in its own scope, and therefore its own DB context, so that a failure
    /// (and any unsaved changes it leaves behind) can't affect any other game.
    /// </summary>
    private async Task ResultGameAsync(Guid gameId, CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<ResultingService>();

            // Null if the game has been resulted (or is otherwise no longer ready) since it was found
            var game = await service.GetGameToResult(gameId);
            if (game is null) return;

            var result = await service.ResultGame(game, []);

            if (result.Status != ResultStatus.Ok)
            {
                LogResultingFailed(gameId, JsonSerializer.Serialize(result.Messages ?? [new() { Value = "Unknown error" }]));
            }
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            LogResultingException(ex, gameId);
        }
    }
}
