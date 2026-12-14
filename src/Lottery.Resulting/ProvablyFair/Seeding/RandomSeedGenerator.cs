using System.Security.Cryptography;

namespace Lottery.Resulting.ProvablyFair.Seeding;

/// <summary>
/// Generates seeds with a cryptographically secure random number generator.
/// </summary>
public sealed class RandomSeedGenerator : ISeedGenerator
{
    public byte[] GenerateSeed() => RandomNumberGenerator.GetBytes(ProvablyFairDraw.SeedLength);
}
