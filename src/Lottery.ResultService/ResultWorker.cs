using Lottery.DB.Entities.Dbo;
using Lottery.Resulting;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Lottery.ResultService;

/// <summary>
/// Periodically, with <see cref="AutomatedResultService"/>: checks the draw inputs of every game that has opened or
/// closed since its last check, then results every game that is ready to be resulted. Games that fail their checks,
/// or whose beacon round can't be obtained in time, are voided.
///
/// Failures are logged and never stop the worker: a game that fails is retried on the next iteration,
/// and doesn't affect other games. A game whose beacon round isn't published yet is skipped until it is.
/// </summary>
public partial class ResultWorker(IServiceScopeFactory scopeFactory, ILogger<ResultWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    #region Generated Logs
    [LoggerMessage(Level = LogLevel.Error, Message = "Unable to find games to result")]
    private partial void LogFindGamesFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Game {gameId} resulted")]
    private partial void LogResulted(Guid gameId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Game {gameId} is waiting for its beacon round, due at {roundPublishedAt}")]
    private partial void LogNotReady(Guid gameId, DateTimeOffset roundPublishedAt);

    [LoggerMessage(Level = LogLevel.Error, Message = "Resulting failed for game {gameId}, and will be retried: {reason}")]
    private partial void LogResultingFailed(Guid gameId, string reason);

    // Critical: voiding is rare, and means something has gone wrong that needs investigating.
    [LoggerMessage(Level = LogLevel.Critical, Message = "Game {gameId} voided ({reason}): {details}")]
    private partial void LogVoided(Guid gameId, GameVoidReason reason, string details);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Game {gameId}'s draw inputs passed their check")]
    private partial void LogInputsCheckPassed(Guid gameId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Unable to find games to check")]
    private partial void LogFindGamesToCheckFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Checking draw inputs failed for game {gameId}, and will be retried")]
    private partial void LogInputsCheckException(Exception exception, Guid gameId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Resulting failed for game {gameId}")]
    private partial void LogResultingException(Exception exception, Guid gameId);
    #endregion

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);

        // Run straight away, then once per interval
        do
        {
            await CheckGamesAsync(stoppingToken);
            await ResultGamesAsync(stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>
    /// Checks the draw inputs of every game that has opened or closed since its last check. Runs before resulting, so a
    /// game that closes at its draw time is checked before it's drawn.
    /// </summary>
    private async Task CheckGamesAsync(CancellationToken stoppingToken)
    {
        List<Guid> gameIds;
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            gameIds = await scope.ServiceProvider.GetRequiredService<AutomatedResultService>().GetGameIdsToCheck();
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            LogFindGamesToCheckFailed(ex);
            return;
        }

        foreach (var gameId in gameIds)
        {
            stoppingToken.ThrowIfCancellationRequested();
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var service = scope.ServiceProvider.GetRequiredService<AutomatedResultService>();
                switch (await service.CheckGameInputsAsync(gameId))
                {
                    case InputsCheckResult.Passed:
                        LogInputsCheckPassed(gameId);
                        break;
                    case InputsCheckResult.Voided voided:
                        LogVoided(gameId, GameVoidReason.InputsCheckFailed, voided.Details);
                        break;
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                LogInputsCheckException(ex, gameId);
            }
        }
    }

    private async Task ResultGamesAsync(CancellationToken stoppingToken)
    {
        List<Guid> gameIds;
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            gameIds = await scope.ServiceProvider.GetRequiredService<AutomatedResultService>().GetGameIdsToResult();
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
            var service = scope.ServiceProvider.GetRequiredService<AutomatedResultService>();

            switch (await service.ResultGameAsync(gameId, stoppingToken))
            {
                case AutomatedResult.Resulted:
                    LogResulted(gameId);
                    break;
                case AutomatedResult.NotReady notReady:
                    LogNotReady(gameId, notReady.RoundPublishedAt);
                    break;
                case AutomatedResult.Failed failed:
                    LogResultingFailed(gameId, failed.Reason);
                    break;
                case AutomatedResult.Voided voided:
                    LogVoided(gameId, voided.Reason, voided.Details);
                    break;
                case AutomatedResult.NoLongerReady:
                    break;
            }
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            LogResultingException(ex, gameId);
        }
    }
}
