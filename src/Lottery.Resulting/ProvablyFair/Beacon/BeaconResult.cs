namespace Lottery.Resulting.ProvablyFair.Beacon;

/// <summary>
/// The outcome of fetching a beacon round. Each case is handled differently by the resulting service, so none of them
/// is an exception.
/// </summary>
public abstract record BeaconResult
{
    /// <summary>
    /// The round was fetched and verified, and can be used for the draw.
    /// </summary>
    /// <param name="Round">The verified beacon round.</param>
    public sealed record Available(BeaconRound Round) : BeaconResult;

    /// <summary>
    /// The round hasn't been published yet. This is normal (a game is due at its draw time, and its round is published
    /// then or shortly after): skip the game, and try again later.
    /// </summary>
    /// <param name="PublishedAt">When the round is due to be published.</param>
    public sealed record NotYetAvailable(DateTimeOffset PublishedAt) : BeaconResult;

    /// <summary>
    /// The round should be available, but no valid round could be obtained: every endpoint failed, returned invalid
    /// data, or the endpoints disagreed. Log it and try again later; the voiding policy decides when to give up.
    /// </summary>
    /// <param name="Reason">
    /// What went wrong, for logging (e.g. each endpoint's failure). Only describes the beacon and its endpoints:
    /// the client never has any of the game's secrets.
    /// </param>
    public sealed record Failed(string Reason) : BeaconResult;
}
