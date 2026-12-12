namespace Lottery.Resulting;

public class Rng
{
    // TODO: Replace with provably fair resulting:
    // - Commit to SHA256(gameId + secret seed) and a future drand round when the game is created.
    // - At draw time, derive the numbers deterministically from HMAC(seed, beacon randomness + gameId).
    // - Reveal the seed after the draw so anyone can verify the result.
    // Until then: Next's upper bound is exclusive, so the last item can never be drawn (use set.Count),
    // and RandomNumberGenerator.GetInt32 should be used instead of Random.Shared.
    public static IEnumerable<T> TakeRandom<T>(IEnumerable<T> items, int count)
    {
        var set = new List<T>(items);
        var results = new List<T>(count);

        for (var i = 0; i < count; i++)
        {
            var index = Random.Shared.Next(0, set.Count - 1);
            results.Add(set[index]);
            set.RemoveAt(index);
        }

        return results;
    }
}