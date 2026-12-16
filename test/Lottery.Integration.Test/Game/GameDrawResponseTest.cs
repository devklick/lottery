using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Lottery.Api.Models.Game.Create;
using Lottery.Api.Models.Game.Edit;
using Lottery.DB.Entities.Dbo;
using Lottery.DB.Entities.Ref;
using Lottery.Resulting.ProvablyFair;

using Microsoft.EntityFrameworkCore;

namespace Lottery.Integration.Test.Game;

/// <summary>
/// What a game publishes about its provably fair draw: enough to verify it, but never the encrypted seed.
/// </summary>
[Collection("Integration")]
public class GameDrawResponseTest(ITestContextAccessor testContextAccessor, IntegrationTestFixture fixture) : IntegrationTestBase(testContextAccessor, fixture)
{
    [Fact]
    public async Task GetGame_BeforeDraw_PublishesCommitmentAndRound_NotTheSeed()
    {
        var game = await Do_AdminCreateGame();
        var draw = await GetDraw(game.Id);

        var response = await GetGame(game.Id);

        var provablyFair = Assert.IsType<Lottery.Api.Models.Game.Get.GetGameResponse.ProvablyFairDraw>(response.ProvablyFair);
        Assert.Equal(1, provablyFair.AlgorithmVersion);
        Assert.Equal(draw.Commitment, provablyFair.Commitment);
        Assert.Equal(draw.BeaconRound, provablyFair.BeaconRound);
        Assert.Null(provablyFair.RevealedSeed);
        Assert.Null(provablyFair.BeaconRandomness);
        Assert.Null(provablyFair.BeaconSignature);
    }

    [Fact]
    public async Task GetGame_BeaconPublishTime_IsTheRoundsTime_AtOrAfterDrawTime()
    {
        var game = await Do_AdminCreateGame();

        var provablyFair = (await GetGame(game.Id)).ProvablyFair!;

        var expected = DrawAlgorithms.Get(DrawAlgorithmVersion.V1DrandQuicknet).Beacon.GetRoundTime(provablyFair.BeaconRound);
        Assert.Equal(expected.UtcDateTime, provablyFair.BeaconPublishTime.ToUniversalTime());
        Assert.True(provablyFair.BeaconPublishTime.ToUniversalTime() >= game.DrawTime.ToUniversalTime());
        Assert.True(provablyFair.BeaconPublishTime.ToUniversalTime() < game.DrawTime.ToUniversalTime().AddSeconds(3));
    }

    [Fact]
    public async Task GetGame_Json_PublishesVersionNumber_AndUtcPublishTime()
    {
        var game = await Do_AdminCreateGame();

        using var json = JsonDocument.Parse(await GetRaw($"/game/{game.Id}"));

        var provablyFair = json.RootElement.GetProperty("value").GetProperty("provablyFair");
        Assert.Equal(JsonValueKind.Number, provablyFair.GetProperty("algorithmVersion").ValueKind);
        Assert.Equal(1, provablyFair.GetProperty("algorithmVersion").GetInt32());

        // Without the Z, a browser would read it as local time.
        Assert.EndsWith("Z", provablyFair.GetProperty("beaconPublishTime").GetString());
    }

    [Fact]
    public async Task GetGame_AfterDraw_PublishesRevealedValues()
    {
        var game = await Do_AdminCreateGame();
        const string seed = "000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f";
        const string randomness = "b22aad4794f7451896f7a371aa46106fd84d919f3f569acd5b2fddf1d1440af3";
        const string signature = "83ad29e4c409f9470fc2ef02f90214df49e02b441a1a241a82d622d9f608ef98fd8b11a029f1bee9d9e83b45088abe72";
        await using (var db = TestContext.Default.CreateDbContext())
        {
            await db.GameDraws.Where(d => d.GameId == game.Id).ExecuteUpdateAsync(u => u
                .SetProperty(d => d.RevealedSeed, seed)
                .SetProperty(d => d.BeaconRandomness, randomness)
                .SetProperty(d => d.BeaconSignature, signature), CancellationToken);
        }

        var provablyFair = (await GetGame(game.Id)).ProvablyFair!;

        Assert.Equal(seed, provablyFair.RevealedSeed);
        Assert.Equal(randomness, provablyFair.BeaconRandomness);
        Assert.Equal(signature, provablyFair.BeaconSignature);
    }

    [Fact]
    public async Task GetGame_Results_AreInDrawOrder_WithPositions()
    {
        var game = await Do_AdminCreateGame();
        int[] drawOrder = [41, 4, 29, 26, 17];
        await using (var db = TestContext.Default.CreateDbContext())
        {
            var selections = await db.GameSelections
                .Where(s => s.GameId == game.Id && drawOrder.Contains(s.SelectionNumber))
                .ToDictionaryAsync(s => s.SelectionNumber, CancellationToken);
            // Inserted out of draw order, so the response's order comes from the positions.
            foreach (var number in drawOrder.Order())
            {
                db.GameResults.Add(new GameResult
                {
                    GameId = game.Id,
                    SelectionId = selections[number].Id,
                    ResultMode = ResultMode.Automated,
                    DrawPosition = Array.IndexOf(drawOrder, number) + 1,
                    CreatedById = selections[number].CreatedById,
                });
            }
            await db.SaveChangesAsync(CancellationToken);
        }

        var results = (await GetGame(game.Id)).Results;

        Assert.Equal(drawOrder, results.Select(r => r.SelectionNumber));
        Assert.Equal([1, 2, 3, 4, 5], results.Select(r => r.DrawPosition));
    }

    [Fact]
    public async Task GetGame_LegacyGameWithoutDraw_HasNoProvablyFairSection()
    {
        var game = await Do_AdminCreateGame();
        await using (var db = TestContext.Default.CreateDbContext())
        {
            await db.GameDrawSecrets.Where(s => s.GameId == game.Id).ExecuteDeleteAsync(CancellationToken);
            await db.GameDraws.Where(d => d.GameId == game.Id).ExecuteDeleteAsync(CancellationToken);
        }

        var response = await GetGame(game.Id);

        Assert.Null(response.ProvablyFair);
    }

    [Fact]
    public async Task NoResponse_EverContainsTheEncryptedSeedOrKeyId()
    {
        await AdminSignIn();
        var createRequest = CreateRequest();

        var createResponse = await TestContext.Default.Client.PostAsJsonAsync("/game", createRequest, CancellationToken);
        Assert.Equal(HttpStatusCode.OK, createResponse.StatusCode);
        var createJson = await createResponse.Content.ReadAsStringAsync(CancellationToken);
        var gameId = JsonDocument.Parse(createJson).RootElement.GetProperty("value").GetProperty("id").GetGuid();

        var editResponse = await TestContext.Default.Client.PostAsJsonAsync($"/game/{gameId}/edit", EditRequest(createRequest), CancellationToken);
        Assert.Equal(HttpStatusCode.OK, editResponse.StatusCode);

        var responses = new Dictionary<string, string>
        {
            ["create"] = createJson,
            ["get"] = await GetRaw($"/game/{gameId}"),
            ["edit"] = await editResponse.Content.ReadAsStringAsync(CancellationToken),
            ["search"] = await GetRaw("/game/search"),
        };

        GameDrawSecret secret;
        await using (var db = TestContext.Default.CreateDbContext())
        {
            secret = await db.GameDrawSecrets.AsNoTracking().SingleAsync(s => s.GameId == gameId, CancellationToken);
        }

        string[] forbidden =
        [
            Convert.ToBase64String(secret.EncryptedSeed),
            Convert.ToHexStringLower(secret.EncryptedSeed),
            Convert.ToHexString(secret.EncryptedSeed),
            secret.KeyId,
        ];

        Assert.All(responses, response =>
        {
            Assert.DoesNotContain("encryptedSeed", response.Value, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("keyId", response.Value, StringComparison.OrdinalIgnoreCase);
            Assert.All(forbidden, value => Assert.DoesNotContain(value, response.Value, StringComparison.OrdinalIgnoreCase));
        });
    }

    private async Task<string> GetRaw(string url)
    {
        var response = await TestContext.Default.Client.GetAsync(url, CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(CancellationToken);
    }

    private async Task<GameDraw> GetDraw(Guid gameId)
    {
        await using var db = TestContext.Default.CreateDbContext();
        return await db.GameDraws.AsNoTracking().SingleAsync(d => d.GameId == gameId, CancellationToken);
    }

    private CreateGameRequestBody CreateRequest()
    {
        var now = TestContext.Default.TimeProvider.UtcNow.UtcDateTime;
        return new CreateGameRequestBody
        {
            StartTime = now.AddMinutes(5),
            CloseTime = now.AddMinutes(10),
            DrawTime = now.AddMinutes(15),
            MaxSelections = 50,
            MaxEntriesPerPlayer = 10,
            Name = "Test Game",
            Prizes = [new() { Position = 1, NumberMatchCount = 5 }],
            SelectionsRequiredForEntry = 5,
            State = ItemState.Enabled,
        };
    }

    private static EditGameRequestBody EditRequest(CreateGameRequestBody created) => new()
    {
        StartTime = created.StartTime,
        CloseTime = created.CloseTime,
        DrawTime = created.DrawTime.AddMinutes(1),
        Name = "Renamed",
        MaxSelections = created.MaxSelections,
        SelectionsRequiredForEntry = created.SelectionsRequiredForEntry,
        State = ItemState.Enabled,
        Prizes = [.. created.Prizes.Select(p => new EditGameRequestBody.Prize { Position = p.Position, NumberMatchCount = p.NumberMatchCount })],
    };
}
