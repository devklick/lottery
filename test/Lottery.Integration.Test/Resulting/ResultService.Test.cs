using Lottery.Common.Models;
using Lottery.DB.Entities.Dbo;
using Lottery.DB.Entities.Ref;
using Lottery.Integration.Test.Data;
using Lottery.Resulting;

namespace Lottery.Integration.Test.Resulting;

[Collection("Integration")]
public class ResultServiceTest(ITestContextAccessor testContextAccessor, IntegrationTestFixture fixture) : ResultingTestBase(testContextAccessor, fixture)
{
    [Fact]
    public async Task GetGameToResult_LoadsDrawAndEncryptedSeed()
    {
        var built = await BuildGameAsync(game => game.Closed().WithDraw());

        var game = await Context.WithResultService(service => service.GetGameToResult(built.Id));

        var draw = Assert.IsType<GameDraw>(game?.Draw);
        Assert.Equal(built.Draw!.Commitment, draw.Commitment);
        Assert.Equal(built.Draw.BeaconRound, draw.BeaconRound);
        var secret = Assert.IsType<GameDrawSecret>(draw.Secret);
        Assert.Equal(built.Draw.Secret!.EncryptedSeed, secret.EncryptedSeed);
        Assert.Equal(built.Draw.Secret.KeyId, secret.KeyId);
    }

    [Fact]
    public async Task GetGameToResult_LegacyGame_HasNoDraw()
    {
        var built = await BuildGameAsync(game => game.Closed());

        var game = await Context.WithResultService(service => service.GetGameToResult(built.Id));

        Assert.NotNull(game);
        Assert.Null(game.Draw);
    }

    [Fact]
    public async Task GetGameToResult_SecretDeleted_LoadsDrawWithoutSecret()
    {
        var built = await BuildGameAsync(game => game.Closed().WithDraw(withSecret: false));

        var game = await Context.WithResultService(service => service.GetGameToResult(built.Id));

        Assert.NotNull(game?.Draw);
        Assert.Null(game.Draw.Secret);
    }

    [Fact]
    public async Task GetGameIdsToResult_IncludesGamesWithAndWithoutDraws()
    {
        var withDraw = await BuildGameAsync(game => game.Closed().WithDraw());
        var legacy = await BuildGameAsync(game => game.Closed());

        var gameIds = await Context.WithResultService(service => service.GetGameIdsToResult());

        Assert.Equal(new[] { withDraw.Id, legacy.Id }.Order(), gameIds.Order());
    }

    [Fact]
    public async Task GetGameIdsToResult_ExcludesDisabled()
    {
        var disabled = await BuildGameAsync(game => game.Closed().WithState(ItemState.Disabled));
        var enabled = await BuildGameAsync(game => game.Closed());

        var gameIds = await Context.WithResultService(service => service.GetGameIdsToResult());

        Assert.Equal(enabled.Id, Assert.Single(gameIds));
        Assert.DoesNotContain(disabled.Id, gameIds);
    }

    [Fact]
    public async Task GetGameIdsToResult_ExcludesFutureDrawTimes()
    {
        var future = await BuildGameAsync(game => game.Future());
        var open = await BuildGameAsync(game => game.Open());
        var closed = await BuildGameAsync(game => game.Closed());

        var gameIds = await Context.WithResultService(service => service.GetGameIdsToResult());

        Assert.Equal(closed.Id, Assert.Single(gameIds));
        Assert.DoesNotContain(future.Id, gameIds);
        Assert.DoesNotContain(open.Id, gameIds);
    }

    [Fact]
    public async Task GetGameIdsToResult_ExcludesResulted()
    {
        var resulted = await BuildGameAsync(game => game
            .Closed()
            .WithResults([1, 2, 3, 4, 5])
            .Resulted());

        // Results saved but prizes never assigned (ResultedAt not set) must still be
        // returned, so that resulting can be retried.
        var partiallyResulted = await BuildGameAsync(game => game
            .Closed()
            .WithResults([1, 2, 3, 4, 5]));

        var notResulted = await BuildGameAsync(game => game.Closed());

        var gameIds = await Context.WithResultService(service => service.GetGameIdsToResult());

        Assert.Equal(
            new[] { partiallyResulted.Id, notResulted.Id }.Order(),
            gameIds.Order());
        Assert.DoesNotContain(resulted.Id, gameIds);
    }

    [Fact]
    public async Task ResultGame_DisallowManualResulting()
    {
        Context.Options.AllowManualResulting = false;
        var game = await BuildGameAsync();
        var winningNumbers = new List<int> { 1, 2, 3, 4, 5 };

        var result = await Context.WithResultService(service => service.ResultGame(game, winningNumbers));

        Assert.Equal(ResultStatus.BadRequest, result.Status);
        Assert.NotNull(result.Messages);
        var message = Assert.Single(result.Messages);
        Assert.Equal("Deterministic winning numbers is disabled", message.Value);
    }

    [Theory]
    [InlineData(GameStatus.Future)]
    [InlineData(GameStatus.Open)]
    [InlineData(GameStatus.Resulted)]
    public async Task ResultGame_NonClosed_Fails(GameStatus status)
    {
        var game = await BuildGameAsync(b => b.InferStatus(status));

        var gameStatus = game.GetGameStatus(Context.TimeProvider.GetUtcNow());

        Assert.Equal(status, gameStatus);

        var result = await Context.WithResultService(s => s.ResultGame(game, []));

        Assert.Equal(ResultStatus.BadRequest, result.Status);
        Assert.NotNull(result.Messages);
        var message = Assert.Single(result.Messages);
        Assert.Equal($"Unable to result game {game.Id} while its in a {gameStatus} state", message.Value);
    }

    [Fact]
    public async Task ResultGame_ThrowsWhenNoTopPrize()
    {
        var game = await BuildGameAsync(b => b.WithPrizes([(Position: 2, NumberMatchCount: 2)]));

        var result = await Assert.ThrowsAsync<Exception>(async () => await Context.WithResultService(s => s.ResultGame(game, [])));

        Assert.Equal($"Game {game.Id} does not have a prize for position 1", result.Message);
    }

    [Fact]
    public async Task ResultGame_WrongWinningNumbersCount_Throws()
    {
        Context.Options.AllowManualResulting = true;
        var game = await BuildGameAsync(g => g.WithPrizes([(1, 5)]));
        var result = await Context.WithResultService(s => s.ResultGame(game, [1]));
        Assert.Equal(ResultStatus.BadRequest, result.Status);
        Assert.NotNull(result.Messages);
        var message = Assert.Single(result.Messages);
        Assert.Equal($"Expected 0 or {5} winning numbers, found {1}", message.Value);
    }

    [Fact]
    public async Task ResultGame_NotEnoughGameSelections_Throws()
    {
        var game = await BuildGameAsync(g => g.WithPrizes([(1, 5)]).WithSelections(4));
        var result = await Context.WithResultService(s => s.ResultGame(game, []));
        Assert.Equal(ResultStatus.BadRequest, result.Status);
        Assert.NotNull(result.Messages);
        var message = Assert.Single(result.Messages);
        Assert.Equal($"Invalid configuration for game {game.Id}. Only {game.Selections.Count} selections but {5} numbers to be drawn", message.Value);
    }

    [Fact]
    public async Task ResultGame_Automated_DrawsAndPersistsResults()
    {
        var game = await BuildGameAsync(g => g.Closed().WithSelections(50));

        var result = await ResultSingleGameAsync([]);

        Assert.Equal(ResultStatus.Ok, result.Status);

        var loaded = await LoadGameAsync(game.Id);
        Assert.Equal(Context.TimeProvider.GetUtcNow().UtcDateTime, loaded.ResultedAt);
        Assert.Equal(5, loaded.Results.Count);
        Assert.All(loaded.Results, r => Assert.Equal(ResultMode.Automated, r.ResultMode));
        Assert.Equal(5, loaded.Results.Select(r => r.SelectionId).Distinct().Count());
        Assert.All(loaded.Results, r => Assert.InRange(r.Selection.SelectionNumber, 1, 50));
    }

    [Fact]
    public async Task ResultGame_Automated_NeverDrawsDisabledSelections()
    {
        // Only 5 enabled selections, and 5 numbers to draw, so the result must be exactly 1-5.
        var game = await BuildGameAsync(g => g.Closed().WithSelections(10, 6, 7, 8, 9, 10));

        var result = await ResultSingleGameAsync([]);

        Assert.Equal(ResultStatus.Ok, result.Status);

        var loaded = await LoadGameAsync(game.Id);
        Assert.Equal([1, 2, 3, 4, 5], loaded.Results.Select(r => r.Selection.SelectionNumber).Order());
    }

    [Fact]
    public async Task ResultGame_Manual_UsesGivenNumbersAndRecordsManualMode()
    {
        Context.Options.AllowManualResulting = true;
        var game = await BuildGameAsync(g => g.Closed());

        var result = await ResultSingleGameAsync([7, 14, 21, 28, 35]);

        Assert.Equal(ResultStatus.Ok, result.Status);

        var loaded = await LoadGameAsync(game.Id);
        Assert.NotNull(loaded.ResultedAt);
        Assert.Equal([7, 14, 21, 28, 35], loaded.Results.Select(r => r.Selection.SelectionNumber).Order());
        Assert.All(loaded.Results, r => Assert.Equal(ResultMode.Manual, r.ResultMode));
    }

    [Theory]
    [InlineData(new[] { 1, 2, 3, 4, 5 }, 1)]
    [InlineData(new[] { 1, 2, 3, 4, 10 }, 2)]
    [InlineData(new[] { 1, 2, 3, 10, 11 }, 3)]
    [InlineData(new[] { 1, 2, 10, 11, 12 }, 4)]
    [InlineData(new[] { 1, 10, 11, 12, 13 }, 5)]
    [InlineData(new[] { 10, 11, 12, 13, 14 }, null)]
    public async Task ResultGame_AssignsPrizeByMatchCount(int[] entryNumbers, int? expectedPrizePosition)
    {
        // Default prizes: position 1 for 5 matches, down to position 5 for 1 match.
        Context.Options.AllowManualResulting = true;
        var game = await BuildGameAsync(g => g.Closed().WithEntry(TestUsers.AppUser1.Id, entryNumbers));

        var result = await ResultSingleGameAsync([1, 2, 3, 4, 5]);

        Assert.Equal(ResultStatus.Ok, result.Status);

        var entry = Assert.Single((await LoadGameAsync(game.Id)).Entries);
        Assert.Equal(expectedPrizePosition, entry.Prize?.GamePrize.Position);
    }

    [Fact]
    public async Task ResultGame_MultipleWinnersOfSamePrize_AllAssigned()
    {
        Context.Options.AllowManualResulting = true;
        var game = await BuildGameAsync(g => g
            .Closed()
            .WithEntry(TestUsers.AppUser1.Id, 1, 2, 3, 4, 5)
            .WithEntry(TestUsers.AppUser2.Id, 1, 2, 3, 4, 5));

        var result = await ResultSingleGameAsync([1, 2, 3, 4, 5]);

        Assert.Equal(ResultStatus.Ok, result.Status);

        var entries = (await LoadGameAsync(game.Id)).Entries;
        Assert.Equal(2, entries.Count);
        Assert.All(entries, e => Assert.Equal(1, e.Prize?.GamePrize.Position));
    }

    [Fact]
    public async Task ResultGame_ResultsPreviouslyDrawn_PrizesAllocatedFromOriginalResults()
    {
        // Simulates resulting having failed after the results were saved, but before
        // prizes were assigned and the game was marked as resulted.
        var game = await BuildGameAsync(g => g
            .Closed()
            .WithEntry(TestUsers.AppUser1.Id, 6, 7, 8, 9, 10)
            .WithResults([6, 7, 8, 9, 10]));
        var originalResultIds = game.Results.Select(r => r.Id).Order().ToList();

        var result = await ResultSingleGameAsync([]);

        Assert.Equal(ResultStatus.Ok, result.Status);

        var loaded = await LoadGameAsync(game.Id);
        Assert.NotNull(loaded.ResultedAt);
        Assert.Equal(originalResultIds, loaded.Results.Select(r => r.Id).Order());
        var entry = Assert.Single(loaded.Entries);
        Assert.Equal(1, entry.Prize?.GamePrize.Position);
    }

    [Fact]
    public async Task ResultGame_SavedResultDisabled_FailsWithoutAssigningPrizes()
    {
        // The saved results are loaded without the disabled one, leaving 4 of the 5 numbers.
        var game = await BuildGameAsync(g => g
            .Closed()
            .WithEntry(TestUsers.AppUser1.Id, 1, 2, 3, 4, 5)
            .WithResults([1, 2, 3, 4, 5])
            .WithDisabledResults(5));

        var result = await ResultSingleGameAsync([]);

        await AssertIncompleteSavedResultsAsync(game.Id, result, usable: 4);
    }

    [Fact]
    public async Task ResultGame_SavedResultSelectionDisabled_FailsWithoutAssigningPrizes()
    {
        // All 5 results are loaded, but only enabled selections are, so one result has no selection.
        var game = await BuildGameAsync(g => g
            .Closed()
            .WithSelections(50, 5)
            .WithEntry(TestUsers.AppUser1.Id, 1, 2, 3, 4, 6)
            .WithResults([1, 2, 3, 4, 5]));

        var result = await ResultSingleGameAsync([]);

        await AssertIncompleteSavedResultsAsync(game.Id, result, usable: 4);
    }

    private async Task AssertIncompleteSavedResultsAsync(Guid gameId, Result<DB.Entities.Dbo.Game> result, int usable)
    {
        Assert.Equal(ResultStatus.ServerError, result.Status);
        Assert.NotNull(result.Messages);
        var message = Assert.Single(result.Messages);
        Assert.Equal($"Game {gameId} has {usable} usable saved results but expected 5", message.Value);

        var loaded = await LoadGameAsync(gameId);
        Assert.Null(loaded.ResultedAt);
        Assert.All(loaded.Entries, e => Assert.Null(e.Prize));
    }

    [Fact]
    public async Task Worker_ResultsEachGameOnlyOnce()
    {
        var game = await BuildGameAsync(g => g.Closed().WithEntry(TestUsers.AppUser1.Id, 1, 2, 3, 4, 5));

        var first = await Context.RunWorkerIterationAsync(CancellationToken);
        var second = await Context.RunWorkerIterationAsync(CancellationToken);

        var (gameId, result) = Assert.Single(first);
        Assert.Equal(game.Id, gameId);
        Assert.IsType<AutomatedResult.Resulted>(result);
        Assert.Empty(second);

        var loaded = await LoadGameAsync(game.Id);
        Assert.Equal(5, loaded.Results.Count);
    }

    /// <summary>
    /// Results the only game waiting to be resulted, loading it the same way the worker does,
    /// so that the game is tracked by the context that <c>ResultService</c> saves with.
    /// </summary>
    private Task<Result<DB.Entities.Dbo.Game>> ResultSingleGameAsync(IEnumerable<int> winningNumbers)
        => Context.WithResultService(async service =>
        {
            var gameId = Assert.Single(await service.GetGameIdsToResult());
            var game = Assert.IsType<DB.Entities.Dbo.Game>(await service.GetGameToResult(gameId));
            return await service.ResultGame(game, winningNumbers);
        });
}
