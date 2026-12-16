namespace Lottery.Resulting.ProvablyFair;

/// <summary>
/// The outcome of drawing a game's winning numbers with <see cref="ProvablyFairDrawer"/>. Each case needs a different
/// response from the caller, so none of them is an exception.
/// </summary>
public abstract record DrawOutcome
{
    /// <summary>
    /// The numbers were drawn, and can be saved along with the reveal.
    /// </summary>
    /// <param name="WinningNumbers">The winning numbers, in draw order.</param>
    /// <param name="Reveal">The values to publish, so that anyone can verify the draw.</param>
    public sealed record Drawn(IReadOnlyList<int> WinningNumbers, DrawReveal Reveal) : DrawOutcome;

    /// <summary>
    /// The beacon round hasn't been published yet. This is normal: skip the game, and try again later.
    /// </summary>
    /// <param name="RoundPublishedAt">When the round is due to be published.</param>
    public sealed record NotReady(DateTimeOffset RoundPublishedAt) : DrawOutcome;

    /// <summary>
    /// The beacon round should be available, but couldn't be fetched or verified. Try again later; the voiding
    /// policy decides when to give up.
    /// </summary>
    /// <param name="Reason">What went wrong, for logging.</param>
    public sealed record BeaconFailed(string Reason) : DrawOutcome;

    /// <summary>
    /// The game can't be drawn as committed, and must never be resulted: its encrypted seed is missing, can't be
    /// decrypted, or doesn't match the commitment, or its configuration can't be drawn. The voiding policy voids it.
    /// </summary>
    /// <param name="Reason">What went wrong, for logging. Never includes the seed.</param>
    public sealed record IntegrityFailed(string Reason) : DrawOutcome;
}

/// <summary>
/// The values published once a game has been drawn, as lowercase hex (as stored on <c>GameDraw</c>), so that anyone can
/// check the seed against the commitment and recompute the draw.
/// </summary>
/// <param name="Seed">The game's seed. Stored as <c>GameDraw.RevealedSeed</c>.</param>
/// <param name="BeaconRandomness">The beacon round's randomness. Stored as <c>GameDraw.BeaconRandomness</c>.</param>
/// <param name="BeaconSignature">The beacon round's signature. Stored as <c>GameDraw.BeaconSignature</c>.</param>
public sealed record DrawReveal(string Seed, string BeaconRandomness, string BeaconSignature);
