namespace Lottery.Resulting.ProvablyFair.Beacon;

/// <summary>
/// Fetches and verifies rounds of a randomness beacon.
///
/// Only ever given the beacon and the round, never any of the game's secrets: it's the part of resulting that talks
/// to the internet, so it has nothing to leak.
///
/// There's one implementation per kind of beacon. Callers holding a <see cref="RandomnessBeacon"/> pattern match it
/// to its concrete type to pick the client.
/// </summary>
/// <typeparam name="TBeacon">The kind of beacon this client fetches.</typeparam>
public interface IBeaconClient<TBeacon> where TBeacon : RandomnessBeacon
{
    /// <summary>
    /// Fetches a round of the given beacon, and verifies it before returning it.
    /// </summary>
    /// <param name="beacon">
    /// The beacon to fetch from: the one pinned by the game's draw algorithm version
    /// (<c>DrawAlgorithms.Get(version).Beacon</c>), which defines its endpoints and how rounds are verified.
    /// </param>
    /// <param name="round">The identifier of the round, in the beacon's format (see <c>GameDraw.BeaconRound</c>).</param>
    /// <param name="cancellationToken">Cancels the fetch.</param>
    /// <returns>
    /// <see cref="BeaconResult.Available"/> with the verified round; <see cref="BeaconResult.NotYetAvailable"/> if it
    /// isn't due yet; otherwise <see cref="BeaconResult.Failed"/>. Endpoint failures are returned as
    /// <see cref="BeaconResult.Failed"/>, not thrown; only cancellation throws.
    /// </returns>
    Task<BeaconResult> GetRoundAsync(TBeacon beacon, string round, CancellationToken cancellationToken);
}
