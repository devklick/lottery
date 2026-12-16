using Lottery.DB.Entities.Dbo;
using Lottery.Integration.Test.Data;
using Lottery.Resulting;
using Lottery.Resulting.ProvablyFair;
using Lottery.Resulting.ProvablyFair.Beacon;

using Microsoft.EntityFrameworkCore;

namespace Lottery.Integration.Test.Resulting;

/// <summary>
/// Resulting games the way the worker does: provably fair draws through the drawer (with a stubbed beacon), and legacy
/// games with the legacy RNG.
/// </summary>
[Collection("Integration")]
public class AutomatedResultServiceTest(ITestContextAccessor testContextAccessor, IntegrationTestFixture fixture) : ResultingTestBase(testContextAccessor, fixture)
{
    [Fact]
    public async Task ResultGame_WithDraw_ResultsAsTheSpecificationsAlgorithmDraws()
    {
        var game = await BuildGameAsync(g => g.Closed().WithDraw());

        var result = await ResultGameAsync(game.Id);

        Assert.IsType<AutomatedResult.Resulted>(result);
        Assert.Equal([game.Draw!.BeaconRound], Context.Beacon.RequestedRounds);

        // Recompute the draw from the stored inputs, as a player would.
        var expected = ProvablyFairDraw.Draw(
            game.Id,
            GameBuilder.DefaultSeed,
            Convert.FromHexString(StubBeaconClient.RandomnessHex),
            Enumerable.Range(1, 50),
            count: 5);
        var loaded = await LoadGameAsync(game.Id);
        Assert.NotNull(loaded.ResultedAt);
        Assert.Equal(expected, loaded.Results.OrderBy(r => r.DrawPosition).Select(r => r.Selection.SelectionNumber));
    }

    [Fact]
    public async Task ResultGame_WithDraw_RevealsTheSeedMatchingTheCommitment_AndDeletesTheSecret()
    {
        var game = await BuildGameAsync(g => g.Closed().WithDraw());

        await ResultGameAsync(game.Id);

        var draw = await LoadDrawAsync(game.Id);
        Assert.Equal(Convert.ToHexStringLower(GameBuilder.DefaultSeed), draw.RevealedSeed);
        Assert.Equal(draw.Commitment, ProvablyFairDraw.Commit(game.Id, Convert.FromHexString(draw.RevealedSeed!)));
        Assert.Equal(StubBeaconClient.RandomnessHex, draw.BeaconRandomness);
        Assert.Equal(StubBeaconClient.SignatureHex, draw.BeaconSignature);
        Assert.Null(draw.Secret);
    }

    [Fact]
    public async Task ResultGame_RoundNotYetAvailable_NotResulted_UntilItIs()
    {
        var game = await BuildGameAsync(g => g.Closed().WithDraw());
        var publishedAt = Context.TimeProvider.GetUtcNow().AddSeconds(30);
        Context.Beacon.Respond = _ => new BeaconResult.NotYetAvailable(publishedAt);

        var notReady = await ResultGameAsync(game.Id);

        Assert.Equal(new AutomatedResult.NotReady(publishedAt), notReady);
        await AssertNotResultedAsync(game.Id);

        Context.Beacon.Respond = StubBeaconClient.Available;

        Assert.IsType<AutomatedResult.Resulted>(await ResultGameAsync(game.Id));
        Assert.NotNull((await LoadGameAsync(game.Id)).ResultedAt);
    }

    [Fact]
    public async Task ResultGame_BeaconFailed_IsRetryableFailure_NotResulted()
    {
        var game = await BuildGameAsync(g => g.Closed().WithDraw());
        Context.Beacon.Respond = _ => new BeaconResult.Failed("endpoints disagree");

        var result = await ResultGameAsync(game.Id);

        var failed = Assert.IsType<AutomatedResult.Failed>(result);
        Assert.Contains("endpoints disagree", failed.Reason);
        await AssertNotResultedAsync(game.Id);
    }

    [Fact]
    public async Task ResultGame_CommitmentMismatch_IntegrityFailed_NeverResulted()
    {
        var game = await BuildGameAsync(g => g.Closed().WithDraw());
        await using (var db = Context.CreateDbContext())
        {
            await db.GameDraws.Where(d => d.GameId == game.Id)
                .ExecuteUpdateAsync(u => u.SetProperty(d => d.Commitment, new string('0', 64)), CancellationToken);
        }

        var result = await ResultGameAsync(game.Id);

        var failed = Assert.IsType<AutomatedResult.IntegrityFailed>(result);
        Assert.Contains("doesn't match its commitment", failed.Reason);
        await AssertNotResultedAsync(game.Id);
    }

    [Fact]
    public async Task ResultGame_MissingSecret_IntegrityFailed_NeverResulted()
    {
        var game = await BuildGameAsync(g => g.Closed().WithDraw(withSecret: false));

        var result = await ResultGameAsync(game.Id);

        Assert.IsType<AutomatedResult.IntegrityFailed>(result);
        Assert.Null((await LoadGameAsync(game.Id)).ResultedAt);
        Assert.Empty(Context.Beacon.RequestedRounds);
    }

    [Fact]
    public async Task ResultGame_LegacyGame_ResultedWithoutTheBeacon()
    {
        var game = await BuildGameAsync(g => g.Closed().WithEntry(TestUsers.AppUser1.Id, 1, 2, 3, 4, 5));

        var result = await ResultGameAsync(game.Id);

        Assert.IsType<AutomatedResult.Resulted>(result);
        Assert.Empty(Context.Beacon.RequestedRounds);
        var loaded = await LoadGameAsync(game.Id);
        Assert.NotNull(loaded.ResultedAt);
        Assert.Equal(5, loaded.Results.Count);
        Assert.All(loaded.Results, r => Assert.Null(r.DrawPosition));
    }

    [Fact]
    public async Task ResultGame_AlreadyResulted_NoLongerReady()
    {
        var game = await BuildGameAsync(g => g.Closed().WithResults([1, 2, 3, 4, 5]).Resulted());

        Assert.IsType<AutomatedResult.NoLongerReady>(await ResultGameAsync(game.Id));
    }

    [Fact]
    public async Task WorkerIteration_HandlesEachGameIndependently()
    {
        var legacy = await BuildGameAsync(g => g.Closed());
        var ready = await BuildGameAsync(g => g.Closed().WithDraw());
        var waiting = await BuildGameAsync(g => g.Closed().WithDraw().WithTimes(
            Context.TimeProvider.GetUtcNow().UtcDateTime.AddMinutes(-15),
            Context.TimeProvider.GetUtcNow().UtcDateTime.AddMinutes(-10),
            Context.TimeProvider.GetUtcNow().UtcDateTime.AddSeconds(-1)));
        var waitingRound = (await LoadDrawAsync(waiting.Id)).BeaconRound;
        Context.Beacon.Respond = round => round == waitingRound
            ? new BeaconResult.NotYetAvailable(Context.TimeProvider.GetUtcNow())
            : StubBeaconClient.Available(round);

        var results = (await Context.RunWorkerIterationAsync(CancellationToken)).ToDictionary(r => r.GameId, r => r.Result);

        Assert.IsType<AutomatedResult.Resulted>(results[legacy.Id]);
        Assert.IsType<AutomatedResult.Resulted>(results[ready.Id]);
        Assert.IsType<AutomatedResult.NotReady>(results[waiting.Id]);
        await AssertNotResultedAsync(waiting.Id);
    }

    private Task<AutomatedResult> ResultGameAsync(Guid gameId)
        => Context.WithAutomatedResultService(service => service.ResultGameAsync(gameId, CancellationToken));

    private async Task AssertNotResultedAsync(Guid gameId)
    {
        var loaded = await LoadGameAsync(gameId);
        Assert.Null(loaded.ResultedAt);
        Assert.Empty(loaded.Results);

        var draw = await LoadDrawAsync(gameId);
        Assert.Null(draw.RevealedSeed);
        Assert.NotNull(draw.Secret);
    }

    private async Task<GameDraw> LoadDrawAsync(Guid gameId)
    {
        await using var db = Context.CreateDbContext();
        return await db.GameDraws.AsNoTracking().Include(d => d.Secret).SingleAsync(d => d.GameId == gameId, CancellationToken);
    }
}
