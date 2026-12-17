using System.Security.Cryptography;

using Lottery.Resulting.ProvablyFair;
using Lottery.Resulting.ProvablyFair.Seeding;

namespace Lottery.Resulting.Test.ProvablyFair;

/// <summary>
/// Tests <see cref="ProvablyFairDraw"/> against the specification (docs/provably-fair.md).
/// The test vectors are copied from its "Test vectors" section, and must never change.
/// </summary>
public class ProvablyFairDrawTest
{
    private static readonly Guid Vector1GameId = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
    private static readonly byte[] Vector1Seed = Convert.FromHexString("000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f");
    private static readonly byte[] Vector1BeaconRandomness = Convert.FromHexString("b22aad4794f7451896f7a371aa46106fd84d919f3f569acd5b2fddf1d1440af3");

    private static readonly Guid Vector2GameId = Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7");
    private static readonly byte[] Vector2Seed = Enumerable.Repeat((byte)0xff, 32).ToArray();
    private static readonly byte[] Vector2BeaconRandomness = new byte[32];

    private static byte[] RandomBytes() => RandomNumberGenerator.GetBytes(32);

    #region Test vectors

    [Fact]
    public void Commit_Vector1()
    {
        Assert.Equal(
            "ee5864f240de352dc198f43372a23bd92efb5621397fb7a1eb566b8a7aaf52ae",
            ProvablyFairDraw.Commit(Vector1GameId, Vector1Seed));
    }

    [Fact]
    public void Commit_Vector2()
    {
        Assert.Equal(
            "7af173b68a9bad753072c5cba536f3f5409307a64333bd5329a03ac0e537a2bd",
            ProvablyFairDraw.Commit(Vector2GameId, Vector2Seed));
    }

    [Fact]
    public void Draw_Vector1()
    {
        var result = ProvablyFairDraw.Draw(Vector1GameId, Vector1Seed, Vector1BeaconRandomness, Enumerable.Range(1, 50), 5);

        Assert.Equal([41, 4, 29, 26, 17], result);
    }

    [Fact]
    public void Draw_Vector2_FullPermutation()
    {
        var result = ProvablyFairDraw.Draw(Vector2GameId, Vector2Seed, Vector2BeaconRandomness, Enumerable.Range(1, 10), 10);

        Assert.Equal([7, 3, 9, 4, 8, 10, 6, 1, 5, 2], result);
    }

    [Fact]
    public void Draw_Vector3_NonContiguousNumbers()
    {
        var result = ProvablyFairDraw.Draw(Vector2GameId, Vector2Seed, Vector2BeaconRandomness, [3, 7, 11, 19, 23, 42], 3);

        Assert.Equal([3, 7, 23], result);
    }

    #endregion

    #region Word stream and uniform

    [Fact]
    public void WordStream_MatchesTheReferenceImplementation()
    {
        // Vector 1's key, and its first two blocks of words, from the specification's Python reference implementation
        var key = Convert.FromHexString("0d6d463d5fc44ee43639f940afce3278e7e9c016cf5982aa2ddd0314e831bb79");
        uint[] expected =
        [
            2426184040, 1495864211, 1098012362, 589737128, 3088123394, 3928536011, 2875882018, 2316486244,
            1383868890, 2941684002, 1057720074, 3340285886, 2005856158, 1536541387, 1720550281, 889553295,
        ];

        var stream = new ProvablyFairDraw.WordStream(key);

        Assert.Equal(expected, expected.Select(_ => stream.Next()));
    }

    [Theory]
    // m = 3: limit = 2^32 - (2^32 mod 3) = 4294967295, so only the maximum word is discarded
    [InlineData(3u, new[] { uint.MaxValue, 7u }, 1u)]
    // m = 10: limit = 4294967290, so the 6 words from 4294967290 up are discarded
    [InlineData(10u, new[] { 4294967290u, 4294967295u, 4294967289u }, 9u)]
    // m = 2^31: limit is 2^32, so nothing is discarded
    [InlineData(2147483648u, new[] { uint.MaxValue }, 2147483647u)]
    public void Uniform_DiscardsWordsAtOrAboveTheLimit(uint m, uint[] words, uint expected)
    {
        var queue = new Queue<uint>(words);

        var result = ProvablyFairDraw.Uniform(queue.Dequeue, m);

        Assert.Equal(expected, result);
        Assert.Empty(queue); // Every word up to the accepted one was used, and no more
    }

    [Fact]
    public void Uniform_OfOne_StillUsesAWord()
    {
        var queue = new Queue<uint>([123u, 456u]);

        Assert.Equal(0u, ProvablyFairDraw.Uniform(queue.Dequeue, 1));
        Assert.Single(queue);
    }

    [Fact]
    public void Uniform_OfZero_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ProvablyFairDraw.Uniform(() => 0, 0));
    }

    #endregion

    #region Draw properties

    [Fact]
    public void Draw_IsDeterministic()
    {
        var seed = RandomBytes();
        var beacon = RandomBytes();
        var gameId = Guid.NewGuid();

        var first = ProvablyFairDraw.Draw(gameId, seed, beacon, Enumerable.Range(1, 50), 6);
        var second = ProvablyFairDraw.Draw(gameId, seed, beacon, Enumerable.Range(1, 50), 6);

        Assert.Equal(first, second);
    }

    [Fact]
    public void Draw_TheOrderOfTheSelectionNumbersDoesNotMatter()
    {
        var shuffled = Enumerable.Range(1, 50).OrderByDescending(n => n % 7).ThenBy(n => -n);

        var result = ProvablyFairDraw.Draw(Vector1GameId, Vector1Seed, Vector1BeaconRandomness, shuffled, 5);

        Assert.Equal([41, 4, 29, 26, 17], result);
    }

    [Fact]
    public void Draw_DependsOnEveryInput()
    {
        var baseline = ProvablyFairDraw.Draw(Vector1GameId, Vector1Seed, Vector1BeaconRandomness, Enumerable.Range(1, 50), 5);

        // Each changed input is very unlikely to give the same five numbers in the same order
        Assert.NotEqual(baseline, ProvablyFairDraw.Draw(Guid.NewGuid(), Vector1Seed, Vector1BeaconRandomness, Enumerable.Range(1, 50), 5));
        Assert.NotEqual(baseline, ProvablyFairDraw.Draw(Vector1GameId, RandomBytes(), Vector1BeaconRandomness, Enumerable.Range(1, 50), 5));
        Assert.NotEqual(baseline, ProvablyFairDraw.Draw(Vector1GameId, Vector1Seed, RandomBytes(), Enumerable.Range(1, 50), 5));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(10, 1)]
    [InlineData(10, 5)]
    [InlineData(10, 10)]
    [InlineData(50, 6)]
    public void Draw_ReturnsCountUniqueSelectionNumbers(int n, int count)
    {
        var numbers = Enumerable.Range(1, n).Select(x => x * 3).ToArray();

        var result = ProvablyFairDraw.Draw(Guid.NewGuid(), RandomBytes(), RandomBytes(), numbers, count);

        Assert.Equal(count, result.Count);
        Assert.Equal(count, result.Distinct().Count());
        Assert.All(result, number => Assert.Contains(number, numbers));
    }

    [Fact]
    public void Draw_CountOfZero_ReturnsNothing()
    {
        Assert.Empty(ProvablyFairDraw.Draw(Guid.NewGuid(), RandomBytes(), RandomBytes(), Enumerable.Range(1, 10), 0));
    }

    [Fact]
    public void Draw_EveryNumberIsDrawnWithRoughlyEqualFrequency()
    {
        // 20,000 single-number draws from 10 numbers: each should be drawn about 2,000 times. The bounds are about
        // 7 standard deviations either side (sd = sqrt(20000 * 0.1 * 0.9) ≈ 42), so a correct implementation won't
        // fail by chance, but a biased one (e.g. never drawing the last number) will.
        const int draws = 20_000;
        var counts = new int[11];
        for (var i = 0; i < draws; i++)
        {
            counts[ProvablyFairDraw.Draw(Guid.NewGuid(), RandomBytes(), RandomBytes(), Enumerable.Range(1, 10), 1)[0]]++;
        }

        Assert.All(Enumerable.Range(1, 10), number => Assert.InRange(counts[number], 1_700, 2_300));
    }

    [Fact]
    public void Draw_EveryPositionIsUniform()
    {
        // Every number should appear in every draw position about equally often, not just overall
        const int draws = 10_000;
        var counts = new int[3, 6];
        for (var i = 0; i < draws; i++)
        {
            var result = ProvablyFairDraw.Draw(Guid.NewGuid(), RandomBytes(), RandomBytes(), Enumerable.Range(1, 5), 3);
            for (var position = 0; position < 3; position++)
            {
                counts[position, result[position]]++;
            }
        }

        // Expected 2,000 each; sd = sqrt(10000 * 0.2 * 0.8) = 40
        for (var position = 0; position < 3; position++)
        {
            for (var number = 1; number <= 5; number++)
            {
                Assert.InRange(counts[position, number], 1_720, 2_280);
            }
        }
    }

    #endregion

    #region Invalid input

    [Fact]
    public void Draw_CountGreaterThanTheNumberOfSelections_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>("count",
            () => ProvablyFairDraw.Draw(Guid.NewGuid(), RandomBytes(), RandomBytes(), Enumerable.Range(1, 5), 6));
    }

    [Fact]
    public void Draw_NegativeCount_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>("count",
            () => ProvablyFairDraw.Draw(Guid.NewGuid(), RandomBytes(), RandomBytes(), Enumerable.Range(1, 5), -1));
    }

    [Fact]
    public void Draw_DuplicateSelectionNumbers_Throws()
    {
        Assert.Throws<ArgumentException>("selectionNumbers",
            () => ProvablyFairDraw.Draw(Guid.NewGuid(), RandomBytes(), RandomBytes(), [1, 2, 2, 3], 2));
    }

    [Theory]
    [InlineData(31)]
    [InlineData(33)]
    public void Draw_SeedNot32Bytes_Throws(int length)
    {
        Assert.Throws<ArgumentException>("seed",
            () => ProvablyFairDraw.Draw(Guid.NewGuid(), new byte[length], RandomBytes(), Enumerable.Range(1, 5), 1));
    }

    [Theory]
    [InlineData(31)]
    [InlineData(33)]
    public void Draw_BeaconRandomnessNot32Bytes_Throws(int length)
    {
        Assert.Throws<ArgumentException>("beaconRandomness",
            () => ProvablyFairDraw.Draw(Guid.NewGuid(), RandomBytes(), new byte[length], Enumerable.Range(1, 5), 1));
    }

    [Theory]
    [InlineData(31)]
    [InlineData(33)]
    public void Commit_SeedNot32Bytes_Throws(int length)
    {
        Assert.Throws<ArgumentException>("seed", () => ProvablyFairDraw.Commit(Guid.NewGuid(), new byte[length]));
    }

    #endregion

    #region Seed generator

    [Fact]
    public void RandomSeedGenerator_Returns32Bytes_DifferentEachTime()
    {
        var generator = new RandomSeedGenerator();

        var first = generator.GenerateSeed();
        var second = generator.GenerateSeed();

        Assert.Equal(ProvablyFairDraw.SeedLength, first.Length);
        Assert.Equal(ProvablyFairDraw.SeedLength, second.Length);
        Assert.NotEqual(first, second);
    }

    #endregion
}
