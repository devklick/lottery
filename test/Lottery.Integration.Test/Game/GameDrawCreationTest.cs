using Lottery.DB.Entities.Dbo;
using Lottery.Resulting.ProvablyFair;
using Lottery.Resulting.ProvablyFair.Encryption;
using Lottery.Test.Common;

using Microsoft.EntityFrameworkCore;

namespace Lottery.Integration.Test.Game;

/// <summary>
/// Creating a game commits to its draw: a seed (stored encrypted, in a separate table) and the beacon round.
/// </summary>
[Collection("Integration")]
public class GameDrawCreationTest(ITestContextAccessor testContextAccessor, IntegrationTestFixture fixture) : IntegrationTestBase(testContextAccessor, fixture)
{
    [Fact]
    public async Task CreateGame_CreatesDraw_WithCommitmentAndRound()
    {
        var game = await Do_AdminCreateGame();

        var draw = await GetDraw(game.Id);

        Assert.Equal(DrawAlgorithms.Current, draw.AlgorithmVersion);
        Assert.Equal(DrawAlgorithms.Get(draw.AlgorithmVersion).Beacon.GetRoundAt(Utc(game.DrawTime)), draw.BeaconRound);
        Assert.Matches("^[0-9a-f]{64}$", draw.Commitment);
        Assert.Null(draw.RevealedSeed);
        Assert.Null(draw.BeaconRandomness);
        Assert.Null(draw.BeaconSignature);
    }

    [Fact]
    public async Task CreateGame_StoresEncryptedSeed_ThatMatchesTheCommitment()
    {
        var game = await Do_AdminCreateGame();

        var draw = await GetDraw(game.Id);

        // Only the resulting service has the private key; the test uses the matching test key.
        var secret = Assert.IsType<GameDrawSecret>(draw.Secret);
        using var decryptor = new SeedDecryptor(TestSeedKeys.CreatePrivateKey());
        Assert.Equal(decryptor.KeyId, secret.KeyId);
        var seed = decryptor.Decrypt(secret.EncryptedSeed, secret.KeyId);
        Assert.Equal(draw.Commitment, ProvablyFairDraw.Commit(game.Id, seed));
    }

    [Fact]
    public async Task CreateGame_DrawIsCreatedByTheGamesCreator()
    {
        var game = await Do_AdminCreateGame();

        await using var db = TestContext.Default.CreateDbContext();
        var createdBy = await db.Games.Where(g => g.Id == game.Id).Select(g => g.CreatedById).SingleAsync(CancellationToken);
        var draw = await GetDraw(game.Id);

        Assert.Equal(createdBy, draw.CreatedById);
    }

    [Fact]
    public async Task CreateGame_EachGameGetsItsOwnSeed()
    {
        var first = await Do_AdminCreateGame();
        var second = await Do_AdminCreateGame();

        var firstDraw = await GetDraw(first.Id);
        var secondDraw = await GetDraw(second.Id);

        Assert.NotEqual(firstDraw.Commitment, secondDraw.Commitment);
        Assert.NotEqual(firstDraw.Secret!.EncryptedSeed, secondDraw.Secret!.EncryptedSeed);
    }

    private async Task<GameDraw> GetDraw(Guid gameId)
    {
        // Connects as the database owner, so it can read the secret (the API can't).
        await using var db = TestContext.Default.CreateDbContext();
        return await db.GameDraws
            .AsNoTracking()
            .Include(d => d.Secret)
            .SingleAsync(d => d.GameId == gameId, CancellationToken);
    }

    private static DateTimeOffset Utc(DateTime time) => new(DateTime.SpecifyKind(time, DateTimeKind.Utc), TimeSpan.Zero);
}
