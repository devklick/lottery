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
    /// The game was voided instead of resulted: its inputs failed their check at draw time, or its beacon round
    /// couldn't be obtained within <see cref="AutomatedResultService.BeaconWaitLimit"/> of the draw time.
    /// </summary>
    /// <param name="Reason">Why, as published with the game.</param>
    /// <param name="Details">What went wrong, for logging. Never includes the seed.</param>
    public sealed record Voided(GameVoidReason Reason, string Details) : AutomatedResult;
}

/// <summary>
/// The outcome of checking a game's draw inputs, when it opens or closes, with <see cref="AutomatedResultService"/>.
/// </summary>
public abstract record InputsCheckResult
{
    /// <summary>The inputs passed the check.</summary>
    public sealed record Passed : InputsCheckResult;

    /// <summary>No check is due any more (e.g. the game was checked or voided since it was found). Nothing to do.</summary>
    public sealed record NoLongerDue : InputsCheckResult;

    /// <summary>The inputs failed the check, so the game was voided.</summary>
    /// <param name="Details">What went wrong, for logging. Never includes the seed.</param>
    public sealed record Voided(string Details) : InputsCheckResult;
}

/// <summary>
/// Results games without manual numbers, as the result worker does: games with a provably fair draw are drawn with
/// <see cref="ProvablyFairDrawer"/>, and legacy games (without a draw) with the legacy <see cref="Rng"/>. Also checks
/// games' draw inputs when they open and close, and voids games as the specification's voiding policy requires.
///
/// Needs the seed decryptor and beacon clients (through <see cref="ProvablyFairDrawer"/>), so only the resulting service
/// can use it. Manual resulting goes directly through <see cref="ResultService"/>.
/// </summary>
public sealed class AutomatedResultService(ResultService resultService, ProvablyFairDrawer drawer, TimeProvider timeProvider)
{
    /// <summary>
    /// How long after its draw time a game waits for its beacon round to be fetched and verified before it's voided.
    /// Part of the operator commitments in the specification: don't change it without updating it there.
    /// </summary>
    public static readonly TimeSpan BeaconWaitLimit = TimeSpan.FromDays(7);

    /// <summary>
    /// Gets the ids of the games waiting to be resulted.
    /// </summary>
    public Task<List<Guid>> GetGameIdsToResult() => resultService.GetGameIdsToResult();

    /// <summary>
    /// Gets the ids of the games whose draw inputs are due to be checked, having opened or closed since their last check.
    /// </summary>
    public Task<List<Guid>> GetGameIdsToCheck() => resultService.GetGameIdsToCheck();

    /// <summary>
    /// Checks a game's draw inputs (the seed against the commitment, and the configuration), if a check is still due.
    /// A game that fails is voided, with its seed revealed if it can be decrypted.
    /// </summary>
    public async Task<InputsCheckResult> CheckGameInputsAsync(Guid gameId)
    {
        var game = await resultService.GetGameToCheck(gameId);
        if (game is null) return new InputsCheckResult.NoLongerDue();

        if (drawer.CheckInputs(game) is { } failed)
        {
            await VoidAsync(game, GameVoidReason.InputsCheckFailed);
            return new InputsCheckResult.Voided(failed.Reason);
        }

        await resultService.MarkInputsChecked(game);
        return new InputsCheckResult.Passed();
    }

    /// <summary>
    /// Loads and results a game, if it's still waiting to be resulted. Voids it instead if its inputs fail their check
    /// at draw time, or its beacon round can't be obtained within <see cref="BeaconWaitLimit"/> of its draw time.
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

        var outcome = await drawer.DrawAsync(game, cancellationToken);
        switch (outcome)
        {
            case DrawOutcome.Drawn drawn:
                return ToAutomatedResult(await resultService.ResultGame(game, drawn));

            case DrawOutcome.IntegrityFailed failed:
                await VoidAsync(game, GameVoidReason.DrawCheckFailed);
                return new AutomatedResult.Voided(GameVoidReason.DrawCheckFailed, failed.Reason);

            case DrawOutcome.NotReady or DrawOutcome.BeaconFailed when BeaconWaitExpired(game):
                await VoidAsync(game, GameVoidReason.BeaconUnavailable);
                return new AutomatedResult.Voided(
                    GameVoidReason.BeaconUnavailable,
                    $"Beacon round {game.Draw.BeaconRound} not available {BeaconWaitLimit.TotalDays} days after the draw time: {Describe(outcome)}");

            case DrawOutcome.NotReady notReady:
                return new AutomatedResult.NotReady(notReady.RoundPublishedAt);

            case DrawOutcome.BeaconFailed:
                return new AutomatedResult.Failed($"Beacon round {game.Draw.BeaconRound} unavailable: {Describe(outcome)}");

            default:
                throw new InvalidOperationException($"Unexpected draw outcome {outcome.GetType().Name}");
        }
    }

    private bool BeaconWaitExpired(Game game)
        => timeProvider.GetUtcNow() >= new DateTimeOffset(DateTime.SpecifyKind(game.DrawTime, DateTimeKind.Utc)) + BeaconWaitLimit;

    /// <summary>
    /// Voids the game, revealing its seed if it can be decrypted. Throws if it can't be saved, so the worker logs it
    /// and tries again.
    /// </summary>
    private async Task VoidAsync(Game game, GameVoidReason reason)
    {
        var result = await resultService.VoidGame(game, reason, drawer.TryDecryptSeedToReveal(game));
        if (result.Status != ResultStatus.Ok)
        {
            throw new InvalidOperationException(
                $"Unable to void game {game.Id}: {string.Join("; ", result.Messages?.Select(m => m.Value) ?? [])}");
        }
    }

    private static string Describe(DrawOutcome outcome) => outcome switch
    {
        DrawOutcome.NotReady notReady => $"not published (due at {notReady.RoundPublishedAt:O})",
        DrawOutcome.BeaconFailed failed => failed.Reason,
        _ => outcome.GetType().Name,
    };

    private static AutomatedResult ToAutomatedResult(Result<Game> result)
        => result.Status == ResultStatus.Ok && result.Value is { } game
            ? new AutomatedResult.Resulted(game)
            : new AutomatedResult.Failed(string.Join("; ", result.Messages?.Select(m => m.Value) ?? ["Unknown error"]));
}
