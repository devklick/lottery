using System.Net;
using System.Net.Http.Json;

using Lottery.Api.Models.Game.Create;
using Lottery.Api.Models.Game.Edit;
using Lottery.DB.Entities.Dbo;
using Lottery.DB.Entities.Ref;
using Lottery.Resulting.ProvablyFair;

using Microsoft.EntityFrameworkCore;

namespace Lottery.Integration.Test.Game;

/// <summary>
/// Editing a game's draw time (only possible while it's in the future) moves its draw to the new time's beacon
/// round, but keeps the seed it committed to.
/// </summary>
[Collection("Integration")]
public class GameDrawEditTest(ITestContextAccessor testContextAccessor, IntegrationTestFixture fixture) : IntegrationTestBase(testContextAccessor, fixture)
{
    [Fact]
    public async Task EditGame_DrawTimeChanged_RecalculatesRound_KeepsCommitmentAndSeed()
    {
        await AdminSignIn();
        var game = await CreateGame();
        var before = await GetDraw(game.Id);
        var newDrawTime = game.DrawTime.AddHours(1);

        var response = await EditGame(game, drawTime: newDrawTime);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var after = await GetDraw(game.Id);
        Assert.Equal(GameDrawFactory.RecalculateBeaconRound(after, newDrawTime), after.BeaconRound);
        Assert.NotEqual(before.BeaconRound, after.BeaconRound);
        Assert.Equal(before.Commitment, after.Commitment);
        Assert.Equal(before.AlgorithmVersion, after.AlgorithmVersion);
        Assert.Equal(before.Secret!.EncryptedSeed, after.Secret!.EncryptedSeed);
        Assert.Equal(before.Secret.KeyId, after.Secret.KeyId);
    }

    [Fact]
    public async Task EditGame_DrawTimeUnchanged_KeepsRound()
    {
        await AdminSignIn();
        var game = await CreateGame();
        var before = await GetDraw(game.Id);

        var response = await EditGame(game, drawTime: game.DrawTime, name: "Renamed");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var after = await GetDraw(game.Id);
        Assert.Equal(before.BeaconRound, after.BeaconRound);
        Assert.Equal(before.Commitment, after.Commitment);
    }

    [Fact]
    public async Task EditGame_DrawTimeChangedOnceOpen_Rejected_KeepsRound()
    {
        await AdminSignIn();
        var game = await CreateGame();
        var before = await GetDraw(game.Id);
        TestContext.Default.SetCurrentTime(new DateTimeOffset(DateTime.SpecifyKind(game.StartTime, DateTimeKind.Utc)).AddMinutes(1));

        var response = await EditGame(game, drawTime: game.DrawTime.AddHours(1));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(before.BeaconRound, (await GetDraw(game.Id)).BeaconRound);
    }

    [Fact]
    public async Task EditGame_LegacyGameWithoutDraw_DrawTimeChanged_Ok()
    {
        await AdminSignIn();
        var game = await CreateGame();
        await using (var db = TestContext.Default.CreateDbContext())
        {
            await db.GameDrawSecrets.Where(s => s.GameId == game.Id).ExecuteDeleteAsync(CancellationToken);
            await db.GameDraws.Where(d => d.GameId == game.Id).ExecuteDeleteAsync(CancellationToken);
        }

        var response = await EditGame(game, drawTime: game.DrawTime.AddHours(1));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using var check = TestContext.Default.CreateDbContext();
        Assert.False(await check.GameDraws.AnyAsync(d => d.GameId == game.Id, CancellationToken));
    }

    private async Task<HttpResponseMessage> EditGame(CreateGameResponse game, DateTime drawTime, string? name = null)
    {
        var request = new EditGameRequestBody
        {
            StartTime = game.StartTime,
            CloseTime = game.CloseTime,
            DrawTime = drawTime,
            Name = name ?? game.Name,
            MaxSelections = game.Selections.Count,
            SelectionsRequiredForEntry = game.SelectionsRequiredForEntry,
            State = ItemState.Enabled,
            Prizes = [.. game.Prizes.Select(p => new EditGameRequestBody.Prize { Position = p.Position, NumberMatchCount = p.NumberMatchCount })],
        };

        return await TestContext.Default.Client.PostAsJsonAsync($"/game/{game.Id}/edit", request, CancellationToken);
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
}
