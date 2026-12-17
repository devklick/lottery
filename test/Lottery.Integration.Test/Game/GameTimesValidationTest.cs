using System.Net;
using System.Net.Http.Json;

using Lottery.Api.Models.Game.Create;
using Lottery.Api.Models.Game.Edit;
using Lottery.DB.Entities.Ref;

using Microsoft.AspNetCore.Mvc;

namespace Lottery.Integration.Test.Game;

/// <summary>
/// A game must close on or before its draw time, as the draw (and the randomness beacon round it uses)
/// is derived from the draw time, and must happen after entries have closed.
/// </summary>
[Collection("Integration")]
public class GameTimesValidationTest(ITestContextAccessor testContextAccessor, IntegrationTestFixture fixture) : IntegrationTestBase(testContextAccessor, fixture)
{
    [Fact]
    public async Task CreateGame_CloseTimeAfterDrawTime_BadRequest()
    {
        await AdminSignIn();
        var request = CreateRequest(closeTimeOffset: TimeSpan.FromMinutes(20), drawTimeOffset: TimeSpan.FromMinutes(15));

        var response = await TestContext.Default.Client.PostAsJsonAsync("/game", request, CancellationToken);

        await AssertCloseTimeInvalidAsync(response);
    }

    [Fact]
    public async Task CreateGame_CloseTimeEqualsDrawTime_Ok()
    {
        await AdminSignIn();
        var request = CreateRequest(closeTimeOffset: TimeSpan.FromMinutes(15), drawTimeOffset: TimeSpan.FromMinutes(15));

        var game = await CreateGame(request);

        Assert.Equal(game.CloseTime, game.DrawTime);
    }

    [Fact]
    public async Task EditGame_CloseTimeAfterDrawTime_BadRequest()
    {
        await AdminSignIn();
        var game = await CreateGame();

        var response = await EditGame(game, closeTime: game.DrawTime.AddMinutes(5), drawTime: game.DrawTime);

        await AssertCloseTimeInvalidAsync(response);
    }

    [Fact]
    public async Task EditGame_CloseTimeEqualsDrawTime_Ok()
    {
        await AdminSignIn();
        var game = await CreateGame();

        var response = await EditGame(game, closeTime: game.DrawTime, drawTime: game.DrawTime);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private CreateGameRequestBody CreateRequest(TimeSpan closeTimeOffset, TimeSpan drawTimeOffset)
    {
        var now = TestContext.Default.TimeProvider.UtcNow.UtcDateTime;
        return new CreateGameRequestBody
        {
            StartTime = now.AddMinutes(5),
            CloseTime = now.Add(closeTimeOffset),
            DrawTime = now.Add(drawTimeOffset),
            MaxSelections = 50,
            MaxEntriesPerPlayer = 10,
            Name = "Test Game",
            Prizes = [new() { Position = 1, NumberMatchCount = 5 }],
            SelectionsRequiredForEntry = 5,
            State = ItemState.Enabled,
        };
    }

    private async Task<HttpResponseMessage> EditGame(CreateGameResponse game, DateTime closeTime, DateTime drawTime)
    {
        var request = new EditGameRequestBody
        {
            StartTime = game.StartTime,
            CloseTime = closeTime,
            DrawTime = drawTime,
            Name = game.Name,
            MaxSelections = game.Selections.Count,
            SelectionsRequiredForEntry = game.SelectionsRequiredForEntry,
            State = ItemState.Enabled,
            Prizes = [.. game.Prizes.Select(p => new EditGameRequestBody.Prize { Position = p.Position, NumberMatchCount = p.NumberMatchCount })],
        };

        return await TestContext.Default.Client.PostAsJsonAsync($"/game/{game.Id}/edit", request, CancellationToken);
    }

    private async Task AssertCloseTimeInvalidAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(CancellationToken);
        Assert.NotNull(body);
        var error = Assert.Single(body.Errors);
        Assert.Equal("CloseTime", error.Key);
        Assert.Equal("CloseTime must be less than or equal to DrawTime", Assert.Single(error.Value));
    }
}
