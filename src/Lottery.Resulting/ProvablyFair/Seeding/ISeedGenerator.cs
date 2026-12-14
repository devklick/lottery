namespace Lottery.Resulting.ProvablyFair.Seeding;

/// <summary>
/// Generates each game's secret seed: the only random part of creating a game's draw.
///
/// An interface so that tests can supply a known seed, and so predict the commitment and the draw.
/// </summary>
public interface ISeedGenerator
{
    /// <summary>
    /// Generates a new seed, of <see cref="ProvablyFairDraw.SeedLength"/> bytes. Never reuse a seed.
    /// </summary>
    public byte[] GenerateSeed();
}
