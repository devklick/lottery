using System.Security.Cryptography;

using Lottery.DB.Entities.Dbo;
using Lottery.DB.Entities.Ref;
using Lottery.Resulting.ProvablyFair;
using Lottery.Resulting.ProvablyFair.Beacon;
using Lottery.Resulting.ProvablyFair.Encryption;
using Lottery.Test.Common;

namespace Lottery.Resulting.Test.ProvablyFair;

public sealed class ProvablyFairDrawerTest : IDisposable
{
    // Vector 1 from docs/provably-fair.md.
    private static readonly Guid GameId = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
    private const string SeedHex = "000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f";
    private const string Round = "1000000";
    private const string RandomnessHex = "b22aad4794f7451896f7a371aa46106fd84d919f3f569acd5b2fddf1d1440af3";
    private const string SignatureHex = "83ad29e4c409f9470fc2ef02f90214df49e02b441a1a241a82d622d9f608ef98fd8b11a029f1bee9d9e83b45088abe72";
    private static readonly int[] ExpectedWinningNumbers = [41, 4, 29, 26, 17];

    private static readonly BeaconResult AvailableRound = new BeaconResult.Available(
        new BeaconRound(Round, Convert.FromHexString(RandomnessHex), Convert.FromHexString(SignatureHex)));

    private readonly SeedEncryptor _encryptor = new(TestSeedKeys.CreatePublicKey());
    private readonly SeedDecryptor _decryptor = new(TestSeedKeys.CreatePrivateKey());

    public void Dispose()
    {
        _encryptor.Dispose();
        _decryptor.Dispose();
    }

    [Fact]
    public async Task Draw_SpecificationVector1_DrawsTheExpectedNumbers_AndReveals()
    {
        var beacon = new StubBeaconClient(AvailableRound);

        var outcome = await Drawer(beacon).DrawAsync(CreateGame(), TestContext.Current.CancellationToken);

        var drawn = Assert.IsType<DrawOutcome.Drawn>(outcome);
        Assert.Equal(ExpectedWinningNumbers, drawn.WinningNumbers);
        Assert.Equal(new DrawReveal(SeedHex, RandomnessHex, SignatureHex), drawn.Reveal);
        Assert.Equal([Round], beacon.RequestedRounds);
    }

    [Fact]
    public async Task Draw_SelectionsInAnyOrder_DrawTheSameNumbers()
    {
        var game = CreateGame();
        game.Selections.Reverse();

        var outcome = await Drawer(new StubBeaconClient(AvailableRound)).DrawAsync(game, TestContext.Current.CancellationToken);

        Assert.Equal(ExpectedWinningNumbers, Assert.IsType<DrawOutcome.Drawn>(outcome).WinningNumbers);
    }

    [Fact]
    public async Task Draw_DisabledSelections_AreNotDrawn()
    {
        var game = CreateGame();
        foreach (var selection in game.Selections.Where(s => ExpectedWinningNumbers.Contains(s.SelectionNumber)))
        {
            selection.State = ItemState.Disabled;
        }

        var outcome = await Drawer(new StubBeaconClient(AvailableRound)).DrawAsync(game, TestContext.Current.CancellationToken);

        var drawn = Assert.IsType<DrawOutcome.Drawn>(outcome);
        Assert.Equal(5, drawn.WinningNumbers.Count);
        Assert.DoesNotContain(drawn.WinningNumbers, ExpectedWinningNumbers.Contains);
    }

    [Fact]
    public async Task Draw_RoundNotYetAvailable_IsNotReady_WithoutDecrypting()
    {
        var publishedAt = DateTimeOffset.UtcNow.AddMinutes(1);
        // A wrong key id: decrypting would fail, so NotReady shows the seed was never decrypted.
        var game = CreateGame(keyId: new string('0', 64));

        var outcome = await Drawer(new StubBeaconClient(new BeaconResult.NotYetAvailable(publishedAt)))
            .DrawAsync(game, TestContext.Current.CancellationToken);

        Assert.Equal(new DrawOutcome.NotReady(publishedAt), outcome);
    }

    [Fact]
    public async Task Draw_BeaconFailed_IsBeaconFailed_WithItsReason()
    {
        var outcome = await Drawer(new StubBeaconClient(new BeaconResult.Failed("endpoints disagree")))
            .DrawAsync(CreateGame(), TestContext.Current.CancellationToken);

        Assert.Equal(new DrawOutcome.BeaconFailed("endpoints disagree"), outcome);
    }

    public static TheoryData<string, string> IntegrityFailures => new()
    {
        { "no secret", "no encrypted seed" },
        { "wrong key id", "can't be decrypted" },
        { "tampered ciphertext", "can't be decrypted" },
        { "different seed", "doesn't match its commitment" },
        { "different game id", "doesn't match its commitment" },
        { "too few selections", "can't be drawn" },
        { "no top prize", "no top prize" },
        { "disabled top prize", "no top prize" },
    };

    [Theory]
    [MemberData(nameof(IntegrityFailures))]
    public async Task Draw_IntegrityFailure_IsNeverDrawn(string failure, string expectedReason)
    {
        var game = failure switch
        {
            "no secret" => WithoutSecret(CreateGame()),
            "wrong key id" => CreateGame(keyId: new string('0', 64)),
            "tampered ciphertext" => Tampered(CreateGame()),
            // Committed to one seed, but another is stored: the seed was swapped after the commitment was published.
            "different seed" => CreateGame(encryptedSeed: RandomNumberGenerator.GetBytes(32)),
            "different game id" => CreateGame(commitmentGameId: Guid.NewGuid()),
            "too few selections" => CreateGame(selectionCount: 4),
            "no top prize" => CreateGame(prizes: [(2, 4)]),
            "disabled top prize" => CreateGame(disabledTopPrize: true),
            _ => throw new ArgumentOutOfRangeException(nameof(failure)),
        };

        var outcome = await Drawer(new StubBeaconClient(AvailableRound)).DrawAsync(game, TestContext.Current.CancellationToken);

        var failed = Assert.IsType<DrawOutcome.IntegrityFailed>(outcome);
        Assert.Contains(expectedReason, failed.Reason);
        Assert.DoesNotContain(SeedHex, failed.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Draw_ConfigurationInvalid_IsReported_BeforeFetchingTheRound()
    {
        var beacon = new StubBeaconClient(new BeaconResult.NotYetAvailable(DateTimeOffset.UtcNow));

        var outcome = await Drawer(beacon).DrawAsync(CreateGame(selectionCount: 4), TestContext.Current.CancellationToken);

        Assert.IsType<DrawOutcome.IntegrityFailed>(outcome);
        Assert.Empty(beacon.RequestedRounds);
    }

    [Fact]
    public async Task Draw_LegacyGame_Throws()
    {
        var game = CreateGame();
        game.Draw = null;

        await Assert.ThrowsAsync<ArgumentException>(
            () => Drawer(new StubBeaconClient(AvailableRound)).DrawAsync(game, TestContext.Current.CancellationToken));
    }

    private ProvablyFairDrawer Drawer(StubBeaconClient beacon) => new(beacon, _decryptor);

    /// <summary>
    /// Vector 1's game: selections 1 to 50 and a top prize matching 5, committed to its seed for round 1000000.
    /// </summary>
    private Game CreateGame(
        string? keyId = null,
        byte[]? encryptedSeed = null,
        Guid? commitmentGameId = null,
        int selectionCount = 50,
        (int Position, int NumberMatchCount)[]? prizes = null,
        bool disabledTopPrize = false)
    {
        var seed = Convert.FromHexString(SeedHex);
        var (ciphertext, encryptorKeyId) = _encryptor.Encrypt(encryptedSeed ?? seed);

        return new Game
        {
            Id = GameId,
            Name = "Test Game",
            StartTime = default,
            CloseTime = default,
            DrawTime = default,
            SelectionsRequiredForEntry = 5,
            MaxEntriesPerPlayer = 10,
            Selections = [.. Enumerable.Range(1, selectionCount).Select(n => new GameSelection { SelectionNumber = n })],
            Prizes = [.. (prizes ?? [(1, 5), (2, 4)]).Select(p => new GamePrize
            {
                GameId = GameId,
                Position = p.Position,
                NumberMatchCount = p.NumberMatchCount,
                State = disabledTopPrize && p.Position == 1 ? ItemState.Disabled : ItemState.Enabled,
            })],
            Draw = new GameDraw
            {
                GameId = GameId,
                AlgorithmVersion = DrawAlgorithmVersion.V1DrandQuicknet,
                Commitment = ProvablyFairDraw.Commit(commitmentGameId ?? GameId, seed),
                BeaconRound = Round,
                Secret = new GameDrawSecret
                {
                    GameId = GameId,
                    EncryptedSeed = ciphertext,
                    KeyId = keyId ?? encryptorKeyId,
                },
            },
        };
    }

    private static Game WithoutSecret(Game game)
    {
        game.Draw!.Secret = null;
        return game;
    }

    private static Game Tampered(Game game)
    {
        game.Draw!.Secret!.EncryptedSeed[0] ^= 0xff;
        return game;
    }

    private sealed class StubBeaconClient(BeaconResult result) : IBeaconClient<DrandBeacon>
    {
        public List<string> RequestedRounds { get; } = [];

        public Task<BeaconResult> GetRoundAsync(DrandBeacon beacon, string round, CancellationToken cancellationToken)
        {
            RequestedRounds.Add(round);
            return Task.FromResult(result);
        }
    }
}
