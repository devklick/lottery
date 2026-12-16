using Lottery.Resulting.ProvablyFair;
using Lottery.Resulting.ProvablyFair.Beacon;

namespace Lottery.Integration.Test.Resulting;

/// <summary>
/// Stands in for drand in resulting tests: returns whatever <see cref="Respond"/> gives for each round, and records
/// the rounds requested.
/// </summary>
public sealed class StubBeaconClient : IBeaconClient<DrandBeacon>
{
    /// <summary>Real quicknet round 1000000's randomness (the specification's vector 1).</summary>
    public const string RandomnessHex = "b22aad4794f7451896f7a371aa46106fd84d919f3f569acd5b2fddf1d1440af3";

    /// <summary>Real quicknet round 1000000's signature.</summary>
    public const string SignatureHex = "83ad29e4c409f9470fc2ef02f90214df49e02b441a1a241a82d622d9f608ef98fd8b11a029f1bee9d9e83b45088abe72";

    /// <summary>
    /// Gives the result for a requested round. By default, every round is available with round 1000000's values.
    /// </summary>
    public Func<string, BeaconResult> Respond { get; set; } = Available;

    public List<string> RequestedRounds { get; } = [];

    public static BeaconResult Available(string round)
        => new BeaconResult.Available(new BeaconRound(round, Convert.FromHexString(RandomnessHex), Convert.FromHexString(SignatureHex)));

    public Task<BeaconResult> GetRoundAsync(DrandBeacon beacon, string round, CancellationToken cancellationToken)
    {
        lock (RequestedRounds) RequestedRounds.Add(round);
        return Task.FromResult(Respond(round));
    }
}
