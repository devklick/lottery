namespace Lottery.Resulting.ProvablyFair.Beacon;

/// <summary>
/// A single, verified output of a randomness beacon.
/// </summary>
/// <param name="Round">
/// The round's identifier, in the beacon's format (for drand, the round number as a decimal string).
/// Stored as <c>GameDraw.BeaconRound</c>.
/// </param>
/// <param name="Randomness">
/// The round's random value (32 bytes): the input to the draw. Stored as <c>GameDraw.BeaconRandomness</c>, as hex.
/// </param>
/// <param name="Signature">
/// The beacon's signature over the round, which proves the randomness came from the beacon.
/// Stored as <c>GameDraw.BeaconSignature</c>, as hex.
/// </param>
/// <remarks>
/// Record equality compares the byte arrays by reference, not by content. Compare rounds from different sources with
/// <see cref="Enumerable.SequenceEqual{TSource}(IEnumerable{TSource}, IEnumerable{TSource})"/> on the arrays.
/// </remarks>
public sealed record BeaconRound(string Round, byte[] Randomness, byte[] Signature);
