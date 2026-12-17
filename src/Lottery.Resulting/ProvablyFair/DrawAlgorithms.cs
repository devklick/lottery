using System.Collections.Frozen;

using Lottery.DB.Entities.Dbo;

namespace Lottery.Resulting.ProvablyFair;

/// <summary>
/// The parameters of a single <see cref="DrawAlgorithmVersion"/>.
/// </summary>
public sealed record DrawAlgorithmDefinition
{
    public required DrawAlgorithmVersion Version { get; init; }

    /// <summary>
    /// The randomness beacon whose output is combined with the game's seed.
    /// </summary>
    public required RandomnessBeacon Beacon { get; init; }
}

/// <summary>
/// The definition of every <see cref="DrawAlgorithmVersion"/>, and which version new games use.
///
/// Definitions must never change once a version has been used, as existing draws are verified
/// against them. Any change requires a new version.
/// </summary>
public static class DrawAlgorithms
{
    /// <summary>
    /// The version used for newly created games.
    /// </summary>
    public static DrawAlgorithmVersion Current => DrawAlgorithmVersion.V1DrandQuicknet;

    private static readonly DrandBeacon DrandQuicknet = new()
    {
        Provider = "drand",
        Network = "quicknet",
        ChainHash = "52db9ba70e0cc0f6eaf7803dd07447a1f5477735fd3f661792ba94600c84e971",
        PublicKey = "83cf0f2896adee7eb8b5f01fcad3912212c437e0073e911fb90022d3e760183c8c4b450b6a0a6c3ac6a5776a2d1064510d1fec758c921cc22b0e17e63aaf4bcb5ed66304de9cf809bd274ca73bab4af5a6e9c76a4bc09e76eae8991ef5ece45a",
        Scheme = "bls-unchained-g1-rfc9380",
        GracePeriodSeconds = 60,
        GenesisTime = DateTimeOffset.FromUnixTimeSeconds(1692803367),
        Period = TimeSpan.FromSeconds(3),
        Endpoints =
        [
            new("https://api.drand.sh"),
            new("https://api2.drand.sh"),
            new("https://api3.drand.sh"),
            new("https://drand.cloudflare.com"),
        ],
    };

    private static readonly FrozenDictionary<DrawAlgorithmVersion, DrawAlgorithmDefinition> Definitions =
        new DrawAlgorithmDefinition[]
        {
            new() { Version = DrawAlgorithmVersion.V1DrandQuicknet, Beacon = DrandQuicknet },
        }
        .ToFrozenDictionary(d => d.Version);

    static DrawAlgorithms()
    {
        // Fail fast if a version is added to the enum without a definition.
        var missing = Enum.GetValues<DrawAlgorithmVersion>().Where(v => !Definitions.ContainsKey(v)).ToList();
        if (missing.Count != 0)
        {
            throw new InvalidOperationException($"No definition for draw algorithm version(s): {string.Join(", ", missing)}");
        }
    }

    /// <summary>
    /// Gets the definition of the given version.
    /// </summary>
    public static DrawAlgorithmDefinition Get(DrawAlgorithmVersion version)
        => Definitions.TryGetValue(version, out var definition)
            ? definition
            : throw new ArgumentOutOfRangeException(nameof(version), version, "Unknown draw algorithm version");
}
