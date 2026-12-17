using Lottery.Resulting.ProvablyFair.Beacon;

namespace Lottery.Resulting.ProvablyFair;

/// <summary>
/// A public source of randomness that publishes values on a fixed schedule, which nobody
/// (including the operator) can know before they are published.
///
/// Each <see cref="DrawAlgorithmDefinition"/> pins exactly one beacon. Rounds are identified by a
/// string (see <c>GameDraw.BeaconRound</c>) so that beacons with other identifier formats can be used.
/// </summary>
public abstract record RandomnessBeacon
{
    /// <summary>
    /// The beacon provider, e.g. "drand".
    /// </summary>
    public required string Provider { get; init; }

    /// <summary>
    /// The provider's network that this beacon refers to, e.g. "quicknet".
    /// </summary>
    public required string Network { get; init; }

    /// <summary>
    /// Base URLs of public endpoints that serve this beacon's output.
    /// </summary>
    public required IReadOnlyList<Uri> Endpoints { get; init; }

    /// <summary>
    /// How long after <see cref="GetRoundTime"/> an endpoint that doesn't have the round yet is treated as
    /// <see cref="BeaconResult.NotYetAvailable"/> rather than as failing. Endpoints can take a moment to serve a new
    /// round, and some return 404 for it until they do.
    ///
    /// Only affects when the round is fetched, not how it's verified.
    /// </summary>
    public required int GracePeriodSeconds { get; init; }

    /// <summary>
    /// The identifier of the first round published at or after <paramref name="time"/>.
    /// This is the round a game commits to, using its draw time.
    /// </summary>
    public abstract string GetRoundAt(DateTimeOffset time);

    /// <summary>
    /// The time at which the given round is published, so callers know when it becomes available.
    /// </summary>
    public abstract DateTimeOffset GetRoundTime(string round);
}

/// <summary>
/// A drand network (https://drand.love). All values are fixed for the lifetime of the network,
/// and are pinned here rather than fetched, so that nothing depends on trusting a relay's /info response.
/// </summary>
public sealed record DrandBeacon : RandomnessBeacon
{
    /// <summary>
    /// The chain hash, which uniquely identifies the drand network.
    /// </summary>
    public required string ChainHash { get; init; }

    /// <summary>
    /// The network's public key (hex), used to verify the BLS signature of each round.
    /// </summary>
    public required string PublicKey { get; init; }

    /// <summary>
    /// The signature scheme the network uses, which determines how signatures are verified.
    /// </summary>
    public required string Scheme { get; init; }

    /// <summary>
    /// The time at which round 1 was published.
    /// </summary>
    public required DateTimeOffset GenesisTime { get; init; }

    /// <summary>
    /// The interval between rounds.
    /// </summary>
    public required TimeSpan Period { get; init; }

    public override string GetRoundAt(DateTimeOffset time)
    {
        var elapsed = time - GenesisTime;
        if (elapsed < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(time), time, $"{Network} has no rounds before {GenesisTime:O}");
        }

        // Round r is published at GenesisTime + (r - 1) * Period. Find the smallest such r at or after time.
        var periodsElapsed = (elapsed.Ticks + Period.Ticks - 1) / Period.Ticks;
        return (periodsElapsed + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public override DateTimeOffset GetRoundTime(string round)
    {
        if (!ulong.TryParse(round, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number) || number == 0)
        {
            throw new ArgumentException($"'{round}' is not a valid drand round", nameof(round));
        }

        return GenesisTime + (Period * (double)(number - 1));
    }
}
