using Lottery.Common.Models;
using Lottery.DB.Entities.Dbo;
using Lottery.DB.Entities.Ref;

namespace Lottery.Integration.Test.Resulting;

[Collection("Integration")]
public class ResultServiceTest(ITestContextAccessor testContextAccessor, IntegrationTestFixture fixture) : ResultingTestBase(testContextAccessor, fixture)
{
    [Fact]
    public async Task GetGamesToResult_ExcludesDisabled()
    {
        var disabled = await ArrangeGameAsync(game => game.Closed().WithState(ItemState.Disabled));
        var enabled = await ArrangeGameAsync(game => game.Closed());

        var games = await Context.WithResultService(service => service.GetGamesToResult());

        var game = Assert.Single(games);
        Assert.Equal(enabled.Id, game.Id);
        Assert.DoesNotContain(games, g => g.Id == disabled.Id);
    }

    [Fact]
    public async Task GetGamesToResult_ExcludesFutureDrawTimes()
    {
        var future = await ArrangeGameAsync(game => game.Future());
        var open = await ArrangeGameAsync(game => game.Open());
        var closed = await ArrangeGameAsync(game => game.Closed());

        var games = await Context.WithResultService(service => service.GetGamesToResult());

        var game = Assert.Single(games);
        Assert.Equal(closed.Id, game.Id);
        Assert.DoesNotContain(games, g => g.Id == future.Id || g.Id == open.Id);
    }

    [Fact]
    public async Task GetGamesToResult_ExcludesResulted()
    {
        var resulted = await ArrangeGameAsync(game => game
            .Closed()
            .WithResults([1, 2, 3, 4, 5])
            .Resulted());

        // Results saved but prizes never assigned (ResultedAt not set) must still be
        // returned, so that resulting can be retried.
        var partiallyResulted = await ArrangeGameAsync(game => game
            .Closed()
            .WithResults([1, 2, 3, 4, 5]));

        var notResulted = await ArrangeGameAsync(game => game.Closed());

        var games = await Context.WithResultService(service => service.GetGamesToResult());

        Assert.Equal(
            new[] { partiallyResulted.Id, notResulted.Id }.Order(),
            games.Select(g => g.Id).Order());
        Assert.DoesNotContain(games, g => g.Id == resulted.Id);
    }

    [Fact]
    public async Task ResultGame_DisallowManualResulting()
    {
        Context.Options.AllowManualResulting = false;
        var game = await ArrangeGameAsync();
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
        var game = await ArrangeGameAsync(b => b.InferStatus(status));

        var gameStatus = game.GetGameStatus(Context.TimeProvider.GetUtcNow());

        Assert.Equal(status, gameStatus);

        var result = await Context.WithResultService(s => s.ResultGame(game, []));

        Assert.Equal(ResultStatus.BadRequest, result.Status);
        Assert.NotNull(result.Messages);
        var message = Assert.Single(result.Messages);
        Assert.Equal($"Unable to result game {game.Id} while its in a {gameStatus} state", message.Value);
    }
}
