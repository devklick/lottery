using Lottery.DB.Entities.Dbo;
using Lottery.Integration.Test.Data;
using Lottery.Resulting;
using Lottery.Resulting.ProvablyFair.Beacon;

using Microsoft.EntityFrameworkCore;

using GameEntity = Lottery.DB.Entities.Dbo.Game;

namespace Lottery.Integration.Test.Resulting;

/// <summary>
/// The voiding policy (see "Operator commitments" in docs/provably-fair.md): a game's draw inputs are checked when it
/// opens and closes, and it's voided if they fail, if they fail again at draw time, or if its beacon round can't be
/// obtained within 7 days of its draw time. A voided game is never resulted, gets no prizes, and has its seed revealed
/// if it can be decrypted.
/// </summary>
[Collection("Integration")]
public class VoidingTest(ITestContextAccessor testContextAccessor, IntegrationTestFixture fixture) : ResultingTestBase(testContextAccessor, fixture)
{
    private static readonly string DefaultSeedHex = Convert.ToHexStringLower(GameBuilder.DefaultSeed);

    #region Checks when the game opens and closes

    [Fact]
    public async Task Check_FutureGame_NotDue()
    {
        await BuildGameAsync(g => g.Future().WithDraw());

        Assert.Empty(await CheckDueGameIds());
    }

    [Fact]
    public async Task Check_LegacyGame_NeverDue()
    {
        await BuildGameAsync(g => g.Open());
        await BuildGameAsync(g => g.Closed());

        Assert.Empty(await CheckDueGameIds());
    }

    [Fact]
    public async Task Check_OpenGame_PassesOnce_ThenAgainWhenItCloses()
    {
        var game = await BuildGameAsync(g => g.Open().WithDraw());

        Assert.IsType<InputsCheckResult.Passed>(await CheckAsync(game.Id));

        var draw = await LoadDrawAsync(game.Id);
        Assert.Equal(Context.TimeProvider.UtcNow.UtcDateTime, draw.OpenCheckedAt);
        Assert.Null(draw.CloseCheckedAt);
        Assert.Empty(await CheckDueGameIds());

        // Close the game: the closing check is now due.
        Context.TimeProvider.UtcNow = new DateTimeOffset(game.CloseTime, TimeSpan.Zero);
        Assert.Equal([game.Id], await CheckDueGameIds());

        Assert.IsType<InputsCheckResult.Passed>(await CheckAsync(game.Id));
        Assert.NotNull((await LoadDrawAsync(game.Id)).CloseCheckedAt);
        Assert.Empty(await CheckDueGameIds());
    }

    [Fact]
    public async Task Check_ClosedGameNeverChecked_RecordsBothChecks()
    {
        var game = await BuildGameAsync(g => g.Closed().WithDraw());

        Assert.IsType<InputsCheckResult.Passed>(await CheckAsync(game.Id));

        var draw = await LoadDrawAsync(game.Id);
        Assert.NotNull(draw.OpenCheckedAt);
        Assert.NotNull(draw.CloseCheckedAt);
    }

    [Fact]
    public async Task Check_CommitmentMismatch_VoidsTheGame_AndRevealsTheSeed()
    {
        var game = await BuildGameAsync(g => g.Open().WithDraw());
        await SetCommitmentAsync(game.Id, new string('0', 64));

        var check = await CheckAsync(game.Id);

        Assert.Contains("doesn't match its commitment", Assert.IsType<InputsCheckResult.Voided>(check).Details);
        await AssertVoidedAsync(game.Id, GameVoidReason.InputsCheckFailed, revealedSeed: DefaultSeedHex);
    }

    [Fact]
    public async Task Check_ConfigurationCantBeDrawn_VoidsTheGame()
    {
        // 4 selections, but the top prize matches 5.
        var game = await BuildGameAsync(g => g.Open().WithSelections(4).WithDraw());

        var check = await CheckAsync(game.Id);

        Assert.Contains("can't be drawn", Assert.IsType<InputsCheckResult.Voided>(check).Details);
        await AssertVoidedAsync(game.Id, GameVoidReason.InputsCheckFailed, revealedSeed: DefaultSeedHex);
    }

    [Fact]
    public async Task Check_SeedCantBeDecrypted_VoidsTheGame_WithoutRevealing()
    {
        var game = await BuildGameAsync(g => g.Open().WithDraw());
        await using (var db = Context.CreateDbContext())
        {
            await db.GameDrawSecrets.Where(s => s.GameId == game.Id)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.KeyId, new string('0', 64)), CancellationToken);
        }

        var check = await CheckAsync(game.Id);

        Assert.Contains("can't be decrypted", Assert.IsType<InputsCheckResult.Voided>(check).Details);
        await AssertVoidedAsync(game.Id, GameVoidReason.InputsCheckFailed, revealedSeed: null);
        // Kept, as it couldn't be revealed.
        Assert.NotNull((await LoadDrawAsync(game.Id)).Secret);
    }

    [Fact]
    public async Task Check_VoidedOrResultedGames_NotDue()
    {
        var game = await BuildGameAsync(g => g.Open().WithDraw());
        await SetCommitmentAsync(game.Id, new string('0', 64));
        await CheckAsync(game.Id);
        await BuildGameAsync(g => g.Closed().WithDraw().WithResults([1, 2, 3, 4, 5]).Resulted());

        Assert.Empty(await CheckDueGameIds());
    }

    [Fact]
    public async Task VoidedGame_IsNeverResulted()
    {
        var game = await BuildGameAsync(g => g.Open().WithDraw().WithEntry(TestUsers.AppUser1.Id, 1, 2, 3, 4, 5));
        await SetCommitmentAsync(game.Id, new string('0', 64));
        await CheckAsync(game.Id);

        Context.TimeProvider.UtcNow = new DateTimeOffset(game.DrawTime, TimeSpan.Zero).AddMinutes(1);
        var results = await Context.RunWorkerIterationAsync(CancellationToken);

        Assert.Empty(results);
        var loaded = await LoadGameAsync(game.Id);
        Assert.Null(loaded.ResultedAt);
        Assert.Empty(loaded.Results);
        Assert.All(loaded.Entries, e => Assert.Null(e.Prize));
    }

    [Fact]
    public async Task WorkerIteration_ChecksBeforeResulting()
    {
        // Past its draw time, but never checked (e.g. the worker was down): the check voids it before it's drawn.
        var game = await BuildGameAsync(g => g.Closed().WithDraw());
        await SetCommitmentAsync(game.Id, new string('0', 64));

        var (checks, results) = await Context.RunWorkerIterationWithChecksAsync(CancellationToken);

        Assert.IsType<InputsCheckResult.Voided>(Assert.Single(checks).Result);
        Assert.Empty(results);
        Assert.Empty(Context.Beacon.RequestedRounds);
        await AssertVoidedAsync(game.Id, GameVoidReason.InputsCheckFailed, revealedSeed: DefaultSeedHex);
    }

    #endregion

    #region Draw time

    [Fact]
    public async Task Draw_CommitmentMismatch_VoidsTheGame_AndRevealsTheSeed()
    {
        var game = await BuildGameAsync(g => g.Closed().WithDraw().WithEntry(TestUsers.AppUser1.Id, 1, 2, 3, 4, 5));
        await SetCommitmentAsync(game.Id, new string('0', 64));

        var result = await ResultGameAsync(game.Id);

        var voided = Assert.IsType<AutomatedResult.Voided>(result);
        Assert.Equal(GameVoidReason.DrawCheckFailed, voided.Reason);
        Assert.Contains("doesn't match its commitment", voided.Details);
        Assert.DoesNotContain(DefaultSeedHex, voided.Details);
        await AssertVoidedAsync(game.Id, GameVoidReason.DrawCheckFailed, revealedSeed: DefaultSeedHex);
        Assert.All((await LoadGameAsync(game.Id)).Entries, e => Assert.Null(e.Prize));
    }

    [Fact]
    public async Task Draw_MissingSecret_VoidsTheGame_WithoutRevealing()
    {
        var game = await BuildGameAsync(g => g.Closed().WithDraw(withSecret: false));

        var result = await ResultGameAsync(game.Id);

        Assert.Equal(GameVoidReason.DrawCheckFailed, Assert.IsType<AutomatedResult.Voided>(result).Reason);
        Assert.Empty(Context.Beacon.RequestedRounds);
        await AssertVoidedAsync(game.Id, GameVoidReason.DrawCheckFailed, revealedSeed: null);
    }

    public static TheoryData<string> BeaconUnavailableOutcomes => ["not yet available", "failed"];

    [Theory]
    [MemberData(nameof(BeaconUnavailableOutcomes))]
    public async Task Draw_BeaconUnavailable_WaitsUpTo7Days_ThenVoids(string outcome)
    {
        var game = await BuildGameAsync(g => g.Closed().WithDraw());
        Context.Beacon.Respond = _ => outcome == "failed"
            ? new BeaconResult.Failed("connection refused")
            : new BeaconResult.NotYetAvailable(Context.TimeProvider.UtcNow);
        var drawTime = new DateTimeOffset(game.DrawTime, TimeSpan.Zero);

        Context.TimeProvider.UtcNow = drawTime + AutomatedResultService.BeaconWaitLimit - TimeSpan.FromSeconds(1);
        var beforeLimit = await ResultGameAsync(game.Id);

        Assert.IsNotType<AutomatedResult.Voided>(beforeLimit);
        Assert.Null((await LoadGameAsync(game.Id)).VoidedAt);

        Context.TimeProvider.UtcNow = drawTime + AutomatedResultService.BeaconWaitLimit;
        var atLimit = await ResultGameAsync(game.Id);

        Assert.Equal(GameVoidReason.BeaconUnavailable, Assert.IsType<AutomatedResult.Voided>(atLimit).Reason);
        await AssertVoidedAsync(game.Id, GameVoidReason.BeaconUnavailable, revealedSeed: DefaultSeedHex);
    }

    [Fact]
    public async Task Draw_RoundAvailableAfterLongDelay_StillResulted()
    {
        // The limit only applies while the round can't be obtained.
        var game = await BuildGameAsync(g => g.Closed().WithDraw());
        Context.TimeProvider.UtcNow = new DateTimeOffset(game.DrawTime, TimeSpan.Zero) + AutomatedResultService.BeaconWaitLimit * 2;

        Assert.IsType<AutomatedResult.Resulted>(await ResultGameAsync(game.Id));
        Assert.Null((await LoadGameAsync(game.Id)).VoidedAt);
    }

    [Fact]
    public async Task VoidGame_AlreadyResulted_Refused()
    {
        await BuildGameAsync(g => g.Closed().WithDraw().WithResults([1, 2, 3, 4, 5]).Resulted());
        var gameId = (await LoadAllGameIdsAsync()).Single();

        var result = await Context.WithResultService(async service =>
        {
            await using var db = Context.CreateDbContext();
            var game = await db.Games.Include(g => g.Draw).SingleAsync(g => g.Id == gameId, CancellationToken);
            return await service.VoidGame(game, GameVoidReason.BeaconUnavailable, null);
        });

        Assert.Equal(Lottery.Common.Models.ResultStatus.BadRequest, result.Status);
        Assert.Null((await LoadGameAsync(gameId)).VoidedAt);
    }

    #endregion

    private Task<List<Guid>> CheckDueGameIds()
        => Context.WithAutomatedResultService(service => service.GetGameIdsToCheck());

    private Task<InputsCheckResult> CheckAsync(Guid gameId)
        => Context.WithAutomatedResultService(service => service.CheckGameInputsAsync(gameId));

    private Task<AutomatedResult> ResultGameAsync(Guid gameId)
        => Context.WithAutomatedResultService(service => service.ResultGameAsync(gameId, CancellationToken));

    private async Task SetCommitmentAsync(Guid gameId, string commitment)
    {
        await using var db = Context.CreateDbContext();
        await db.GameDraws.Where(d => d.GameId == gameId)
            .ExecuteUpdateAsync(u => u.SetProperty(d => d.Commitment, commitment), CancellationToken);
    }

    private async Task<List<Guid>> LoadAllGameIdsAsync()
    {
        await using var db = Context.CreateDbContext();
        return await db.Games.Select(g => g.Id).ToListAsync(CancellationToken);
    }

    private async Task AssertVoidedAsync(Guid gameId, GameVoidReason reason, string? revealedSeed)
    {
        var game = await LoadGameAsync(gameId);
        Assert.Equal(Context.TimeProvider.UtcNow.UtcDateTime, game.VoidedAt);
        Assert.Equal(reason, game.VoidReason);
        Assert.Equal(GameStatus.Voided, game.GetGameStatus(Context.TimeProvider.UtcNow));
        Assert.Null(game.ResultedAt);
        Assert.Empty(game.Results);

        var draw = await LoadDrawAsync(gameId);
        Assert.Equal(revealedSeed, draw.RevealedSeed);
        if (revealedSeed is not null) Assert.Null(draw.Secret);

        Assert.DoesNotContain(gameId, await Context.WithAutomatedResultService(service => service.GetGameIdsToResult()));
    }

    private async Task<GameDraw> LoadDrawAsync(Guid gameId)
    {
        await using var db = Context.CreateDbContext();
        return await db.GameDraws.AsNoTracking().Include(d => d.Secret).SingleAsync(d => d.GameId == gameId, CancellationToken);
    }
}
