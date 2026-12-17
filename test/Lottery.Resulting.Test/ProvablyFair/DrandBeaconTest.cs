using Lottery.DB.Entities.Dbo;
using Lottery.Resulting.ProvablyFair;

namespace Lottery.Resulting.Test.ProvablyFair;

/// <summary>
/// Tests version 1's beacon (drand quicknet) against the specification (docs/provably-fair.md, "Randomness beacon").
/// </summary>
public class DrandBeaconTest
{
    private static readonly DrandBeacon Quicknet =
        Assert.IsType<DrandBeacon>(DrawAlgorithms.Get(DrawAlgorithmVersion.V1DrandQuicknet).Beacon);

    private static readonly DateTimeOffset Genesis = DateTimeOffset.Parse("2023-08-23T15:09:27Z");

    [Fact]
    public void Parameters_MatchTheSpecification()
    {
        // These are pinned by version 1 and must never change: existing draws are verified against them
        Assert.Equal("drand", Quicknet.Provider);
        Assert.Equal("quicknet", Quicknet.Network);
        Assert.Equal("52db9ba70e0cc0f6eaf7803dd07447a1f5477735fd3f661792ba94600c84e971", Quicknet.ChainHash);
        Assert.Equal(
            "83cf0f2896adee7eb8b5f01fcad3912212c437e0073e911fb90022d3e760183c8c4b450b6a0a6c3ac6a5776a2d1064510d1fec758c921cc22b0e17e63aaf4bcb5ed66304de9cf809bd274ca73bab4af5a6e9c76a4bc09e76eae8991ef5ece45a",
            Quicknet.PublicKey);
        Assert.Equal("bls-unchained-g1-rfc9380", Quicknet.Scheme);
        Assert.Equal(1692803367, Quicknet.GenesisTime.ToUnixTimeSeconds());
        Assert.Equal(Genesis, Quicknet.GenesisTime);
        Assert.Equal(TimeSpan.FromSeconds(3), Quicknet.Period);
        Assert.Equal(
            ["https://api.drand.sh/", "https://api2.drand.sh/", "https://api3.drand.sh/", "https://drand.cloudflare.com/"],
            Quicknet.Endpoints.Select(e => e.ToString()));
    }

    [Theory]
    // The specification's examples
    [InlineData("2026-12-20T20:00:00Z", "34997812")]  // published at exactly this time
    [InlineData("2026-12-20T20:00:01Z", "34997813")]  // the next round, published at 20:00:03
    // A real round (vector 1)
    [InlineData("2023-09-27T08:29:24Z", "1000000")]
    // Genesis is round 1; anything after it is the next round
    [InlineData("2023-08-23T15:09:27Z", "1")]
    [InlineData("2023-08-23T15:09:27.0000001Z", "2")]
    [InlineData("2023-08-23T15:09:30Z", "2")]
    [InlineData("2023-08-23T15:09:30.0000001Z", "3")]
    public void GetRoundAt_IsTheFirstRoundAtOrAfterTheTime(string time, string expectedRound)
    {
        Assert.Equal(expectedRound, Quicknet.GetRoundAt(DateTimeOffset.Parse(time)));
    }

    [Fact]
    public void GetRoundAt_UsesTheInstantNotTheOffset()
    {
        // 21:00:00+01:00 is 20:00:00Z
        Assert.Equal("34997812", Quicknet.GetRoundAt(DateTimeOffset.Parse("2026-12-20T21:00:00+01:00")));
    }

    [Fact]
    public void GetRoundAt_BeforeGenesis_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>("time", () => Quicknet.GetRoundAt(Genesis.AddTicks(-1)));
    }

    [Theory]
    [InlineData("1", "2023-08-23T15:09:27Z")]
    [InlineData("2", "2023-08-23T15:09:30Z")]
    [InlineData("1000000", "2023-09-27T08:29:24Z")]
    [InlineData("34997812", "2026-12-20T20:00:00Z")]
    [InlineData("34997813", "2026-12-20T20:00:03Z")]
    public void GetRoundTime_IsWhenTheRoundIsPublished(string round, string expectedTime)
    {
        Assert.Equal(DateTimeOffset.Parse(expectedTime), Quicknet.GetRoundTime(round));
    }

    [Theory]
    [InlineData("1")]
    [InlineData("1000000")]
    [InlineData("34997812")]
    [InlineData("4000000000")]
    public void GetRoundAt_OfARoundsTime_IsThatRound(string round)
    {
        Assert.Equal(round, Quicknet.GetRoundAt(Quicknet.GetRoundTime(round)));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData(" 1")]
    [InlineData("1.0")]
    [InlineData("1e6")]
    [InlineData("abc")]
    [InlineData("")]
    public void GetRoundTime_InvalidRound_Throws(string round)
    {
        Assert.Throws<ArgumentException>("round", () => Quicknet.GetRoundTime(round));
    }
}
