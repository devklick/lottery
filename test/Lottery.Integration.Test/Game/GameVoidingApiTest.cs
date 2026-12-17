using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Lottery.Api.Models.Entry.Create;
using Lottery.Api.Models.Entry.Edit;
using Lottery.Api.Models.Game.Create;
using Lottery.Api.Models.Game.Edit;
using Lottery.Api.Models.Game.Result;
using Lottery.Api.Models.Game.Search;
using Lottery.DB.Entities.Dbo;
using Lottery.DB.Entities.Ref;

using Microsoft.EntityFrameworkCore;

namespace Lottery.Integration.Test.Game;

/// <summary>
/// How the API treats voided games, and the rules that keep a game's draw inputs and entries fixed once they matter.
/// </summary>
[Collection("Integration")]
public class GameVoidingApiTest(ITestContextAccessor testContextAccessor, IntegrationTestFixture fixture) : IntegrationTestBase(testContextAccessor, fixture)
{
    [Fact]
    public async Task GetGame_Voided_PublishesStatusTimeAndReason()
    {
        var game = await Do_AdminCreateGame();
        var voidedAt = await VoidAsync(game.Id, GameVoidReason.InputsCheckFailed);

        var response = await GetGame(game.Id);

        Assert.Equal(GameStatus.Voided, response.GameStatus);
        Assert.Equal(voidedAt, response.VoidedAt!.Value.ToUniversalTime());
        Assert.Equal(GameVoidReason.InputsCheckFailed, response.VoidReason);

        // Published by name, like the game status.
        using var json = JsonDocument.Parse(await TestContext.Default.Client.GetStringAsync($"/game/{game.Id}", CancellationToken));
        var value = json.RootElement.GetProperty("value");
        Assert.Equal("InputsCheckFailed", value.GetProperty("voidReason").GetString());
        Assert.Equal("Voided", value.GetProperty("gameStatus").GetString());
    }

    [Fact]
    public async Task GetGame_NotVoided_HasNoVoidDetails()
    {
        var game = await Do_AdminCreateGame();

        var response = await GetGame(game.Id);

        Assert.Null(response.VoidedAt);
        Assert.Null(response.VoidReason);
    }

    [Fact]
    public async Task SearchGames_VoidedGames_OnlyMatchTheVoidedStatus()
    {
        var game = await Do_AdminCreateGame();
        await VoidAsync(game.Id, GameVoidReason.InputsCheckFailed);

        var voided = await SearchGames(Search(GameStatus.Voided), expectedTotalGames: 1);
        await SearchGames(Search(GameStatus.Future, GameStatus.Open, GameStatus.Closed, GameStatus.Resulted), expectedTotalGames: 0);

        Assert.Equal(game.Id, Assert.Single(voided).Id);
    }

    [Fact]
    public async Task CreateEntry_VoidedOpenGame_Rejected()
    {
        var game = await Do_AdminCreateGame();
        OpenGame(game);
        await VoidAsync(game.Id, GameVoidReason.InputsCheckFailed);
        await User1SignIn();

        var response = await PostEntryAsync(game.Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task EditEntry_OpenGame_Ok()
    {
        var game = await Do_AdminCreateGame();
        OpenGame(game);
        await User1SignIn();
        var entry = await CreateEntry(game.Id);

        var response = await PostEditEntryAsync(entry.Id, [1, 2, 3, 4, 5]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task EditEntry_AfterGameCloses_Rejected()
    {
        // Once a game closes, its round may be published, and with it the result: an entry must not change then.
        var game = await Do_AdminCreateGame();
        OpenGame(game);
        await User1SignIn();
        var entry = await CreateEntry(game.Id, [11, 12, 13, 14, 15]);
        TestContext.Default.SetCurrentTime(new DateTimeOffset(game.CloseTime, TimeSpan.Zero));

        var response = await PostEditEntryAsync(entry.Id, [1, 2, 3, 4, 5]);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using var db = TestContext.Default.CreateDbContext();
        var numbers = await db.EntrySelections
            .Where(s => s.EntryId == entry.Id && s.State == ItemState.Enabled)
            .Select(s => s.GameSelection.SelectionNumber)
            .ToListAsync(CancellationToken);
        Assert.Equal([11, 12, 13, 14, 15], numbers.Order());
    }

    [Fact]
    public async Task EditEntry_VoidedGame_Rejected()
    {
        var game = await Do_AdminCreateGame();
        OpenGame(game);
        await User1SignIn();
        var entry = await CreateEntry(game.Id);
        await VoidAsync(game.Id, GameVoidReason.InputsCheckFailed);

        var response = await PostEditEntryAsync(entry.Id, [1, 2, 3, 4, 5]);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task EditGame_Voided_Rejected()
    {
        await AdminSignIn();
        var game = await CreateGame();
        await VoidAsync(game.Id, GameVoidReason.InputsCheckFailed);

        var response = await PostEditGameAsync(game, request => request.Name = "Renamed");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task EditGame_PrizesChangedWhileFuture_Ok()
    {
        await AdminSignIn();
        var game = await CreateGame();

        var response = await PostEditGameAsync(game, request => request.Prizes.RemoveAll(p => p.Position == 5));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task EditGame_PrizesChangedOnceOpen_Rejected()
    {
        // The top prize's match count is how many numbers are drawn: an input to the draw, fixed once players can enter.
        await AdminSignIn();
        var game = await CreateGame();
        OpenGame(game);

        var response = await PostEditGameAsync(game, request => request.Prizes.RemoveAll(p => p.Position == 5));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains((await GetGame(game.Id)).Prizes, p => p.Position == 5);
    }

    [Fact]
    public async Task EditGame_PrizesUnchangedOnceOpen_Ok()
    {
        await AdminSignIn();
        var game = await CreateGame();
        OpenGame(game);

        var response = await PostEditGameAsync(game, _ => { });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ResultGame_WithoutNumbers_GameWithDraw_NotDrawnWithLegacyRng()
    {
        await AdminSignIn();
        var game = await CreateGame();
        TestContext.Default.SetCurrentTime(new DateTimeOffset(game.DrawTime, TimeSpan.Zero).AddMinutes(1));

        var response = await TestContext.Default.Client.PostAsJsonAsync(
            $"/game/{game.Id}/result", new ResultGameRequestBody { WinningSelections = [] }, CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null((await GetGame(game.Id)).ResultedAt);
    }

    private void OpenGame(CreateGameResponse game)
        => TestContext.Default.SetCurrentTime(new DateTimeOffset(game.StartTime, TimeSpan.Zero).AddMinutes(1));

    private async Task<DateTime> VoidAsync(Guid gameId, GameVoidReason reason)
    {
        var voidedAt = TestContext.Default.TimeProvider.UtcNow.UtcDateTime;
        await using var db = TestContext.Default.CreateDbContext();
        await db.Games.Where(g => g.Id == gameId).ExecuteUpdateAsync(u => u
            .SetProperty(g => g.VoidedAt, voidedAt)
            .SetProperty(g => g.VoidReason, reason), CancellationToken);
        return voidedAt;
    }

    private static SearchGamesRequestQuery Search(params GameStatus[] statuses) => new()
    {
        GameStatus = [.. statuses],
        Limit = 10,
        Page = 1,
    };

    private Task<HttpResponseMessage> PostEntryAsync(Guid gameId)
        => TestContext.Default.Client.PostAsJsonAsync("/entry", new CreateEntryRequestBody
        {
            GameId = gameId,
            Selections = [.. new[] { 11, 12, 13, 14, 15 }.Select(CreateEntryRequestBody.Selection.Create)],
        }, CancellationToken);

    private Task<HttpResponseMessage> PostEditEntryAsync(Guid entryId, int[] numbers)
        => TestContext.Default.Client.PostAsJsonAsync($"/entry/{entryId}/edit", new EditEntryRequestBody
        {
            Selections = [.. numbers.Select(EditEntryRequestBody.Selection.Create)],
        }, CancellationToken);

    private Task<HttpResponseMessage> PostEditGameAsync(CreateGameResponse game, Action<EditGameRequestBody> change)
    {
        var request = new EditGameRequestBody
        {
            StartTime = game.StartTime,
            CloseTime = game.CloseTime,
            DrawTime = game.DrawTime,
            Name = game.Name,
            MaxSelections = game.Selections.Count,
            SelectionsRequiredForEntry = game.SelectionsRequiredForEntry,
            State = ItemState.Enabled,
            Prizes = [.. game.Prizes.OrderBy(p => p.Position).Select(p => new EditGameRequestBody.Prize { Position = p.Position, NumberMatchCount = p.NumberMatchCount })],
        };
        change(request);
        return TestContext.Default.Client.PostAsJsonAsync($"/game/{game.Id}/edit", request, CancellationToken);
    }
}
