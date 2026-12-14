namespace Lottery.Resulting.Test;

public class RngTest
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(10, 3)]
    [InlineData(10, 10)]
    public void TakeRandom_ReturnsCountDistinctItems(int n, int count)
    {
        var items = Enumerable.Range(1, n).ToList();

        var result = Rng.TakeRandom(items, count);

        Assert.Equal(count, result.Count);
        Assert.Equal(count, result.Distinct().Count());
        Assert.All(result, item => Assert.Contains(item, items));
    }

    [Fact]
    public void TakeRandom_EveryItemIsTakenWithRoughlyEqualFrequency()
    {
        // 20,000 single-item draws from 10 items: about 2,000 each (sd ≈ 42). Previously the last item could never be
        // taken, as the random index's upper bound excluded it.
        const int draws = 20_000;
        var counts = new int[11];
        for (var i = 0; i < draws; i++)
        {
            counts[Rng.TakeRandom(Enumerable.Range(1, 10), 1)[0]]++;
        }

        Assert.All(Enumerable.Range(1, 10), item => Assert.InRange(counts[item], 1_700, 2_300));
    }

    [Fact]
    public void TakeRandom_CountGreaterThanItems_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>("count", () => Rng.TakeRandom([1, 2, 3], 4));
    }

    [Fact]
    public void TakeRandom_NegativeCount_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>("count", () => Rng.TakeRandom([1, 2, 3], -1));
    }
}
