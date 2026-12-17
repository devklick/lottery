using Lottery.Common.Models;
using Lottery.DB.Entities.Dbo;
using Lottery.Integration.Test.Data;
using Lottery.Resulting.ProvablyFair;

using Microsoft.EntityFrameworkCore;

using GameEntity = Lottery.DB.Entities.Dbo.Game;

namespace Lottery.Integration.Test.Resulting;

/// <summary>
/// Saving the result of a provably fair draw: the results, prizes and reveal are saved, and the encrypted seed
/// deleted, in one transaction.
/// </summary>
[Collection("Integration")]
public class ProvablyFairResultingTest(ITestContextAccessor testContextAccessor, IntegrationTestFixture fixture) : ResultingTestBase(testContextAccessor, fixture)
{
    private const string SeedHex = "000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f";
    private const string RandomnessHex = "b22aad4794f7451896f7a371aa46106fd84d919f3f569acd5b2fddf1d1440af3";
    private const string SignatureHex = "83ad29e4c409f9470fc2ef02f90214df49e02b441a1a241a82d622d9f608ef98fd8b11a029f1bee9d9e83b45088abe72";

    private static readonly DrawReveal Reveal = new(SeedHex, RandomnessHex, SignatureHex);

    [Fact]
    public async Task ResultGame_Drawn_SavesResultsPrizesAndReveal_AndDeletesSecret()
    {
        var game = await BuildGameAsync(g => g
            .Closed()
            .WithDraw()
            .WithEntry(TestUsers.AppUser1.Id, 41, 4, 29, 26, 17)
            .WithEntry(TestUsers.AppUser2.Id, 41, 4, 29, 26, 1));

        var result = await ResultDrawnAsync(game.Id, new DrawOutcome.Drawn([41, 4, 29, 26, 17], Reveal));

        Assert.Equal(ResultStatus.Ok, result.Status);

        var loaded = await LoadGameAsync(game.Id);
        Assert.NotNull(loaded.ResultedAt);
        Assert.Equal([41, 4, 29, 26, 17], loaded.Results.OrderBy(r => r.DrawPosition).Select(r => r.Selection.SelectionNumber));
        Assert.Equal([1, 2, 3, 4, 5], loaded.Results.Select(r => r.DrawPosition).Order());
        Assert.All(loaded.Results, r => Assert.Equal(ResultMode.Automated, r.ResultMode));
        Assert.Equal(1, loaded.Entries.Single(e => e.CreatedById == TestUsers.AppUser1.Id).Prize?.GamePrize.Position);
        Assert.Equal(2, loaded.Entries.Single(e => e.CreatedById == TestUsers.AppUser2.Id).Prize?.GamePrize.Position);

        var draw = await LoadDrawAsync(game.Id);
        Assert.Equal(SeedHex, draw.RevealedSeed);
        Assert.Equal(RandomnessHex, draw.BeaconRandomness);
        Assert.Equal(SignatureHex, draw.BeaconSignature);
        Assert.Null(draw.Secret);
    }

    [Fact]
    public async Task ResultGame_Drawn_FailureWhileSaving_RollsEverythingBack()
    {
        // Fails on the final save, after the results have already been written: a seed too long for its column.
        var game = await BuildGameAsync(g => g.Closed().WithDraw().WithEntry(TestUsers.AppUser1.Id, 41, 4, 29, 26, 17));
        var badReveal = Reveal with { Seed = SeedHex + "00" };

        await Assert.ThrowsAsync<DbUpdateException>(
            () => ResultDrawnAsync(game.Id, new DrawOutcome.Drawn([41, 4, 29, 26, 17], badReveal)));

        var loaded = await LoadGameAsync(game.Id);
        Assert.Null(loaded.ResultedAt);
        Assert.Empty(loaded.Results);
        Assert.All(loaded.Entries, e => Assert.Null(e.Prize));

        var draw = await LoadDrawAsync(game.Id);
        Assert.Null(draw.RevealedSeed);
        Assert.NotNull(draw.Secret);
    }

    [Fact]
    public async Task ResultGame_Drawn_LegacyGame_Rejected()
    {
        var game = await BuildGameAsync(g => g.Closed());

        var result = await ResultDrawnAsync(game.Id, new DrawOutcome.Drawn([41, 4, 29, 26, 17], Reveal));

        Assert.Equal(ResultStatus.BadRequest, result.Status);
        Assert.Null((await LoadGameAsync(game.Id)).ResultedAt);
    }

    [Theory]
    [InlineData(new[] { 41, 4, 29, 26 })]
    [InlineData(new[] { 41, 4, 29, 26, 17, 1 })]
    [InlineData(new[] { 41, 4, 29, 26, 51 })]
    public async Task ResultGame_Drawn_NumbersDontFitGame_NotResulted(int[] numbers)
    {
        var game = await BuildGameAsync(g => g.Closed().WithDraw());

        var result = await ResultDrawnAsync(game.Id, new DrawOutcome.Drawn(numbers, Reveal));

        Assert.Equal(ResultStatus.ServerError, result.Status);
        await AssertNotResultedAsync(game.Id);
    }

    [Fact]
    public async Task ResultGame_Drawn_DisabledSelection_NotResulted()
    {
        var game = await BuildGameAsync(g => g.Closed().WithDraw().WithSelections(50, 17));

        var result = await ResultDrawnAsync(game.Id, new DrawOutcome.Drawn([41, 4, 29, 26, 17], Reveal));

        Assert.Equal(ResultStatus.ServerError, result.Status);
        await AssertNotResultedAsync(game.Id);
    }

    [Fact]
    public async Task ResultGame_Drawn_MatchingSavedResults_AreReused()
    {
        var game = await BuildGameAsync(g => g
            .Closed()
            .WithDraw()
            .WithEntry(TestUsers.AppUser1.Id, 41, 4, 29, 26, 17)
            .WithResults([4, 17, 26, 29, 41]));
        var originalResultIds = game.Results.Select(r => r.Id).Order().ToList();

        var result = await ResultDrawnAsync(game.Id, new DrawOutcome.Drawn([41, 4, 29, 26, 17], Reveal));

        Assert.Equal(ResultStatus.Ok, result.Status);
        var loaded = await LoadGameAsync(game.Id);
        Assert.Equal(originalResultIds, loaded.Results.Select(r => r.Id).Order());
        // Saved before positions existed: they're added from the draw.
        Assert.Equal([41, 4, 29, 26, 17], loaded.Results.OrderBy(r => r.DrawPosition).Select(r => r.Selection.SelectionNumber));
        Assert.Equal(1, Assert.Single(loaded.Entries).Prize?.GamePrize.Position);
        Assert.Equal(SeedHex, (await LoadDrawAsync(game.Id)).RevealedSeed);
    }

    [Fact]
    public async Task ResultGame_Drawn_DifferentSavedResults_NotResulted()
    {
        var game = await BuildGameAsync(g => g.Closed().WithDraw().WithResults([1, 2, 3, 4, 5]));

        var result = await ResultDrawnAsync(game.Id, new DrawOutcome.Drawn([41, 4, 29, 26, 17], Reveal));

        Assert.Equal(ResultStatus.ServerError, result.Status);
        await AssertNotResultedAsync(game.Id);
    }

    [Fact]
    public async Task ResultGame_NoNumbers_GameWithDraw_IsNotDrawnWithLegacyRng()
    {
        var game = await BuildGameAsync(g => g.Closed().WithDraw());

        var result = await Context.WithResultService(async service =>
            await service.ResultGame((await service.GetGameToResult(game.Id))!, []));

        Assert.Equal(ResultStatus.BadRequest, result.Status);
        await AssertNotResultedAsync(game.Id);
    }

    [Fact]
    public async Task ResultGame_Manual_GameWithDraw_NeverRevealsOrDeletesTheSecret()
    {
        Context.Options.AllowManualResulting = true;
        var game = await BuildGameAsync(g => g.Closed().WithDraw());

        var result = await Context.WithResultService(async service =>
            await service.ResultGame((await service.GetGameToResult(game.Id))!, [7, 14, 21, 28, 35]));

        Assert.Equal(ResultStatus.Ok, result.Status);
        var loaded = await LoadGameAsync(game.Id);
        Assert.NotNull(loaded.ResultedAt);
        Assert.All(loaded.Results, r => Assert.Equal(ResultMode.Manual, r.ResultMode));
        Assert.All(loaded.Results, r => Assert.Null(r.DrawPosition));

        var draw = await LoadDrawAsync(game.Id);
        Assert.Null(draw.RevealedSeed);
        Assert.Null(draw.BeaconRandomness);
        Assert.Null(draw.BeaconSignature);
        Assert.NotNull(draw.Secret);
    }

    [Fact]
    public async Task ResultGame_LegacyGame_HasNoDrawPositions()
    {
        var game = await BuildGameAsync(g => g.Closed());

        var result = await Context.WithResultService(async service =>
            await service.ResultGame((await service.GetGameToResult(game.Id))!, []));

        Assert.Equal(ResultStatus.Ok, result.Status);
        var loaded = await LoadGameAsync(game.Id);
        Assert.Equal(5, loaded.Results.Count);
        Assert.All(loaded.Results, r => Assert.Null(r.DrawPosition));
    }

    private Task<Result<GameEntity>> ResultDrawnAsync(Guid gameId, DrawOutcome.Drawn drawn)
        => Context.WithResultService(async service =>
        {
            var game = Assert.IsType<GameEntity>(await service.GetGameToResult(gameId));
            return await service.ResultGame(game, drawn);
        });

    private async Task AssertNotResultedAsync(Guid gameId)
    {
        var loaded = await LoadGameAsync(gameId);
        Assert.Null(loaded.ResultedAt);
        Assert.All(loaded.Entries, e => Assert.Null(e.Prize));

        var draw = await LoadDrawAsync(gameId);
        Assert.Null(draw.RevealedSeed);
        Assert.NotNull(draw.Secret);
    }

    private async Task<GameDraw> LoadDrawAsync(Guid gameId)
    {
        await using var db = Context.CreateDbContext();
        return await db.GameDraws
            .AsNoTracking()
            .Include(d => d.Secret)
            .SingleAsync(d => d.GameId == gameId, CancellationToken);
    }
}
