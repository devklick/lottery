using System.Security.Cryptography;

using Lottery.DB.Entities.Dbo;
using Lottery.Resulting.ProvablyFair.Encryption;
using Lottery.Resulting.ProvablyFair.Seeding;

namespace Lottery.Resulting.ProvablyFair;

public sealed class GameDrawFactory(ISeedGenerator seedGenerator, SeedEncryptor seedEncryptor)
{
    public GameDraw Create(Guid gameId, DateTime drawTime, DrawAlgorithmVersion? drawAlgorithmVersion = null)
    {
        var algorithm = DrawAlgorithms.Get(drawAlgorithmVersion ?? DrawAlgorithms.Current);

        byte[] seed = [];

        try
        {
            seed = seedGenerator.GenerateSeed();
            var commit = ProvablyFairDraw.Commit(gameId, seed);
            var (encryptedSeed, keyId) = seedEncryptor.Encrypt(seed);
            var targetRoundId = algorithm.Beacon.GetRoundAt(ToUtc(drawTime));

            return new GameDraw
            {
                AlgorithmVersion = algorithm.Version,
                BeaconRound = targetRoundId,
                Commitment = commit,
                GameId = gameId,
                Secret = new GameDrawSecret
                {
                    GameId = gameId,
                    KeyId = keyId,
                    EncryptedSeed = encryptedSeed,
                }
            };
        }
        finally
        {
            CryptographicOperations.ZeroMemory(seed);
        }
    }

    /// <summary>
    /// The beacon round for an existing draw with a new draw time, using the draw's own algorithm version (not
    /// <see cref="DrawAlgorithms.Current"/>), so editing a game never changes how its draw is made.
    /// </summary>
    public static string RecalculateBeaconRound(GameDraw draw, DateTime drawTime)
    {
        ArgumentNullException.ThrowIfNull(draw);
        return DrawAlgorithms.Get(draw.AlgorithmVersion).Beacon.GetRoundAt(ToUtc(drawTime));
    }

    /// <summary>
    /// Draw times are stored as UTC, so an unspecified kind is treated as UTC. A local time (e.g. from a request
    /// with an offset) is converted, rather than relabelled.
    /// </summary>
    private static DateTimeOffset ToUtc(DateTime time) => time.Kind switch
    {
        DateTimeKind.Local => new DateTimeOffset(time.ToUniversalTime(), TimeSpan.Zero),
        _ => new DateTimeOffset(DateTime.SpecifyKind(time, DateTimeKind.Utc), TimeSpan.Zero),
    };
}
