using System.Security.Cryptography;

namespace Lottery.Resulting;

/// <summary>
/// Draws for legacy games: those created before provably fair resulting, which have no <c>GameDraw</c>.
/// These draws can't be verified. Games with a <c>GameDraw</c> are drawn with
/// <see cref="ProvablyFair.ProvablyFairDraw"/>.
/// </summary>
public static class Rng
{
    /// <summary>
    /// Takes <paramref name="count"/> distinct items, chosen uniformly at random with a cryptographically secure
    /// random number generator, in the order they were drawn.
    /// </summary>
    public static IReadOnlyList<T> TakeRandom<T>(IEnumerable<T> items, int count)
    {
        var set = new List<T>(items);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, set.Count);

        var results = new List<T>(count);
        for (var i = 0; i < count; i++)
        {
            // The upper bound is exclusive, so every remaining item can be chosen
            var index = RandomNumberGenerator.GetInt32(set.Count);
            results.Add(set[index]);
            set.RemoveAt(index);
        }

        return results;
    }
}
