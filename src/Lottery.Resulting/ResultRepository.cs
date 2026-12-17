using Lottery.DB.Context;
using Lottery.DB.Entities.Dbo;
using Lottery.DB.Entities.Ref;
using Lottery.DB.Repository;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Lottery.Resulting;

public class ResultRepository(LotteryDBContext db, TimeProvider timeProvider) : RepositoryBase<LotteryDBContext>(db)
{
    private readonly TimeProvider _timeProvider = timeProvider;

    public async Task<List<Guid>> GetGameIdsToResult()
        => await GamesToResult().Select(g => g.Id).ToListAsync();

    /// <summary>
    /// Gets a single game, with everything needed to result it, if it is still waiting to be resulted.
    /// </summary>
    public async Task<Game?> GetGameToResult(Guid gameId)
        => await GamesToResult().SingleOrDefaultAsync(g => g.Id == gameId);

    /// <summary>
    /// Gets the ids of games with a provably fair draw whose inputs are due to be checked.
    /// </summary>
    public async Task<List<Guid>> GetGameIdsToCheck()
        => await GamesToCheck().Select(g => g.Id).ToListAsync();

    /// <summary>
    /// Gets a single game, with everything needed to check its draw's inputs, if a check is still due.
    /// </summary>
    public async Task<Game?> GetGameToCheck(Guid gameId)
        => await WithDrawInputs(GamesToCheck()).SingleOrDefaultAsync(g => g.Id == gameId);

    /// <summary>
    /// Games that are ready to be resulted, including everything needed to result them.
    /// </summary>
    private IQueryable<Game> GamesToResult()
        => WithDrawInputs(_db.Games
            .Where(g => g.State == ItemState.Enabled)
            .Where(g => g.DrawTime <= _timeProvider.GetUtcNow())
            .Where(g => g.ResultedAt == null)
            // Voided games are never resulted.
            .Where(g => g.VoidedAt == null));

    /// <summary>
    /// Games with a provably fair draw whose inputs are due to be checked: they've opened, or closed, since they were
    /// last checked. Voided and resulted games are never checked.
    /// </summary>
    private IQueryable<Game> GamesToCheck()
    {
        var now = _timeProvider.GetUtcNow();
        return _db.Games
            .Where(g => g.State == ItemState.Enabled)
            .Where(g => g.ResultedAt == null && g.VoidedAt == null)
            .Where(g => g.Draw != null)
            .Where(g => (g.StartTime <= now && g.Draw!.OpenCheckedAt == null)
                || (g.CloseTime <= now && g.Draw!.CloseCheckedAt == null));
    }

    /// <summary>
    /// Includes everything needed to draw a game, or check its draw's inputs.
    /// </summary>
    private static IQueryable<Game> WithDrawInputs(IQueryable<Game> games)
    {
        return games
            // Only enabled selections can be drawn
            .Include(g => g.Selections.Where(s => s.State == ItemState.Enabled))
            .Include(g => g.Prizes)
            // Results will exist if a previous attempt failed after drawing but before
            // allocating prizes. They're needed so the same results are re-used.
            .Include(g => g.Results.Where(r => r.State == ItemState.Enabled))
            // The draw's inputs, including the encrypted seed, which only the resulting service can read. Null for
            // legacy games; the secret is null once the seed has been revealed.
            .Include(g => g.Draw).ThenInclude(d => d!.Secret)
            .AsSplitQuery();
    }

    /// <summary>
    /// Starts a transaction on this repository's context. Commit it, or dispose it to roll back.
    /// </summary>
    public async Task<IDbContextTransaction> BeginTransactionAsync() => await _db.Database.BeginTransactionAsync();

    /// <summary>
    /// Deletes a draw's encrypted seed on the next save, once the seed has been revealed.
    /// </summary>
    public void RemoveDrawSecret(GameDrawSecret secret) => _db.GameDrawSecrets.Remove(secret);

    public async Task AddGameResults(IEnumerable<GameResult> winningSelections)
        => await _db.GameResults.AddRangeAsync(winningSelections);

    public async Task<List<(GamePrize Prize, IEnumerable<Entry> WinningEntries)>> GetPrizeWinners(Guid gameId, IEnumerable<Guid> winningGameSelectionIds)
    {
        // TODO: Something not right here. When a prize is set up with NumberMatchDCount=1, players 
        // who got 1 number correct are not winning a prize

        // Grab the prizes that are available to be won in this game
        var prizes = await _db.GamePrizes
            .Where(gp => gp.GameId == gameId)
            .Where(gp => gp.State == ItemState.Enabled)
            .ToListAsync();

        // Grab the entries and their selections that have 
        // got at least one number correct
        var winners = await _db.EntrySelections
            .Where(es => winningGameSelectionIds.Contains(es.GameSelectionId))
            .Where(es => es.State == ItemState.Enabled)
            .Include(x => x.Entry)
            .Where(e => e.Entry.State == ItemState.Enabled)
            .Include(x => x.Entry.CreatedBy)
            .GroupBy(es => es.EntryId)
            .Select(x => new { EntryId = x.Key, WinningSelections = x.ToList() })
            .ToListAsync();

        var result = new List<(GamePrize Prize, IEnumerable<Entry> WinningEntries)>();

        // Work through the prizes from first to last (smallest number 1 = largest prize)
        foreach (var prize in prizes.OrderBy(r => r.Position))
        {
            // Find the entries that won this prize, if any. 
            // Since entries that have won prize 1 cannot also win prize 2, 
            // we need to be sure to exclude them if they've already been allocated a prize
            var winningEntries = winners
                .Where(we => we.WinningSelections.Count == prize.NumberMatchCount)
                .Where(we => !result.Any(r => r.WinningEntries.Any(e => e.Id == we.EntryId)))
                .SelectMany(we => we.WinningSelections.Select(ws => ws.Entry)).Distinct().ToList();

            result.Add((prize, winningEntries));
        }

        return result;
    }

    public async Task AddEntryPrizes(IEnumerable<EntryPrize> entryPrizes)
        => await _db.EntryPrizes.AddRangeAsync(entryPrizes);
}