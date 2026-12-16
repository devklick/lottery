using Lottery.Common.Models;
using Lottery.DB.Entities.Dbo;
using Lottery.Resulting.ProvablyFair;

namespace Lottery.Resulting;

/// <summary>
/// The outcome of resulting a game automatically with <see cref="AutomatedResultService"/>.
/// </summary>
public abstract record AutomatedResult
{
    /// <summary>The game was resulted.</summary>
    public sealed record Resulted(Game Game) : AutomatedResult;

    /// <summary>The game is no longer waiting to be resulted (e.g. it was resulted since it was found). Nothing to do.</summary>
    public sealed record NoLongerReady : AutomatedResult;

    /// <summary>
    /// The game's beacon round hasn't been published yet. This is normal: try again later.
    /// </summary>
    /// <param name="RoundPublishedAt">When the round is due to be published.</param>
    public sealed record NotReady(DateTimeOffset RoundPublishedAt) : AutomatedResult;

    /// <summary>
    /// Resulting failed, but may succeed if tried again later (e.g. the beacon couldn't be reached).
    /// </summary>
    /// <param name="Reason">What went wrong, for logging.</param>
    public sealed record Failed(string Reason) : AutomatedResult;

    /// <summary>
    /// The game can't be drawn as committed (see <see cref="DrawOutcome.IntegrityFailed"/>), and must never be
    /// resulted. Trying again won't help: the voiding policy voids it.
    /// </summary>
    /// <param name="Reason">What went wrong, for logging. Never includes the seed.</param>
    public sealed record IntegrityFailed(string Reason) : AutomatedResult;
}

/// <summary>
/// Results games without manual numbers, as the result worker does: games with a provably fair draw are drawn with
/// <see cref="ProvablyFairDrawer"/>, and legacy games (without a draw) with the legacy <see cref="Rng"/>.
///
/// Needs the seed decryptor and beacon clients (through <see cref="ProvablyFairDrawer"/>), so only the resulting service
/// can use it. Manual resulting goes directly through <see cref="ResultService"/>.
/// </summary>
public sealed class AutomatedResultService(ResultService resultService, ProvablyFairDrawer drawer)
{
    /// <summary>
    /// Gets the ids of the games waiting to be resulted.
    /// </summary>
    public Task<List<Guid>> GetGameIdsToResult() => resultService.GetGameIdsToResult();

    /// <summary>
    /// Loads and results a game, if it's still waiting to be resulted.
    /// </summary>
    /// <param name="gameId">The game to result.</param>
    /// <param name="cancellationToken">Cancels fetching the beacon round.</param>
    public async Task<AutomatedResult> ResultGameAsync(Guid gameId, CancellationToken cancellationToken)
    {
        // Null if the game has been resulted (or is otherwise no longer ready) since it was found.
        var game = await resultService.GetGameToResult(gameId);
        if (game is null) return new AutomatedResult.NoLongerReady();

        if (game.Draw is null)
        {
            return ToAutomatedResult(await resultService.ResultGame(game, []));
        }

        return await drawer.DrawAsync(game, cancellationToken) switch
        {
            DrawOutcome.Drawn drawn => ToAutomatedResult(await resultService.ResultGame(game, drawn)),
            DrawOutcome.NotReady notReady => new AutomatedResult.NotReady(notReady.RoundPublishedAt),
            DrawOutcome.BeaconFailed failed => new AutomatedResult.Failed($"Beacon round {game.Draw.BeaconRound} unavailable: {failed.Reason}"),
            DrawOutcome.IntegrityFailed failed => new AutomatedResult.IntegrityFailed(failed.Reason),
            var outcome => throw new InvalidOperationException($"Unexpected draw outcome {outcome.GetType().Name}"),
        };
    }

    private static AutomatedResult ToAutomatedResult(Result<Game> result)
        => result.Status == ResultStatus.Ok && result.Value is { } game
            ? new AutomatedResult.Resulted(game)
            : new AutomatedResult.Failed(string.Join("; ", result.Messages?.Select(m => m.Value) ?? ["Unknown error"]));
}
