using Lottery.Common.Models;
using Lottery.DB.Entities.Dbo;
using Lottery.Resulting.Options;
using Lottery.Resulting.ProvablyFair;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lottery.Resulting;

public partial class ResultService(
    ResultRepository repository,
    ILogger<ResultService> logger,
    TimeProvider timeProvider,
    IOptions<ResultServiceOptions> settings)
{
    private readonly ResultRepository _repository = repository;
    private readonly ILogger<ResultService> _logger = logger;


    #region Generated Logs
    [LoggerMessage(Level = LogLevel.Information, Message = "Found {count} games to result")]
    private partial void LogGamesFound(int count);

    [LoggerMessage(Level = LogLevel.Trace, Message = "{method} {gameId}, [{winningNumbers}]")]
    private partial void LogTraceResultGame(string method, Guid gameId, IEnumerable<int> winningNumbers);

    [LoggerMessage(Level = LogLevel.Information, Message = "Results for game {gameId} are [{winningNumbers}]")]
    private partial void LogWinningNumbers(Guid gameId, IEnumerable<int> winningNumbers);

    [LoggerMessage(Level = LogLevel.Information, Message = "No winners for prize {position} in game {gameId}")]
    private partial void LogNoPrizesWon(int position, Guid gameId);

    [LoggerMessage(LogLevel.Debug, Message = "{winnerCount} winner(s) for prize {position} in game {gameId}: [{playerEntryMessages}]")]
    private partial void LogPrizesWon(int winnerCount, int position, Guid gameId, IEnumerable<string> playerEntryMessages);
    #endregion

    public async Task<List<Guid>> GetGameIdsToResult()
    {
        _logger.LogTrace(nameof(GetGameIdsToResult));
        var gameIds = await _repository.GetGameIdsToResult();
        LogGamesFound(gameIds.Count);
        return gameIds;
    }

    /// <summary>
    /// Gets a game, with everything needed to result it, if it is still waiting to be resulted.
    /// Returns null if it has been resulted (or otherwise is no longer ready) since it was found.
    /// </summary>
    public async Task<Game?> GetGameToResult(Guid gameId)
        => await _repository.GetGameToResult(gameId);

    /// <summary>
    /// Results a game with manual numbers, or, given none, draws it with the legacy <see cref="Rng"/>.
    ///
    /// Games with a provably fair draw (<see cref="Game.Draw"/>) can't be drawn here: draw them with
    /// <see cref="ProvablyFairDrawer"/>, and result them with <see cref="ResultGame(Game, DrawOutcome.Drawn)"/>.
    /// They can still be resulted manually (when allowed), which never reveals their seed, as the API can't decrypt it.
    /// </summary>
    public async Task<Result<Game>> ResultGame(Game game, IEnumerable<int> winningNumbers)
    {
        LogTraceResultGame(nameof(ResultGame), game.Id, winningNumbers);

        if (!settings.Value.AllowManualResulting && winningNumbers.Any())
        {
            return new Result<Game>
            {
                Status = ResultStatus.BadRequest,
                Messages = [new() { Value = "Deterministic winning numbers is disabled" }]
            };
        }

        if (ValidateCanResult(game) is { } invalid) return invalid;

        if (game.Draw is not null && !winningNumbers.Any())
        {
            return new Result<Game>
            {
                Status = ResultStatus.BadRequest,
                Messages = [new() { Value = $"Game {game.Id} has a provably fair draw, so must be drawn with {nameof(ProvablyFairDrawer)}" }]
            };
        }

        // Determine how many numbers need to be picked
        var numbersToDraw = GetNumbersToDraw(game);

        // If winning numbers have been specified but are invalid, return error
        if (winningNumbers.Any() && winningNumbers.Count() != numbersToDraw)
        {
            return new Result<Game>
            {
                Status = ResultStatus.BadRequest,
                Messages = [new() { Value = $"Expected 0 or {numbersToDraw} winning numbers, found {winningNumbers.Count()}" }]
            };
        }
        else if (!winningNumbers.Any() && game.Selections.Count < numbersToDraw)
        {
            return new Result<Game>
            {
                Status = ResultStatus.BadRequest,
                Messages = [new() { Value = $"Invalid configuration for game {game.Id}. Only {game.Selections.Count} selections but {numbersToDraw} numbers to be drawn" }]
            };
        }

        // Pick the winning game selections
        var resultMode = winningNumbers.Any() ? ResultMode.Manual : ResultMode.Automated;
        var winningSelections = GetWinningSelections(game, winningNumbers, numbersToDraw).ToList();

        // Saved results are written in a single save, so there should be exactly as many as there are
        // numbers to draw. Fewer usable results means the data has been changed since (e.g. a result or
        // its selection has been disabled), and prizes must not be assigned from an incomplete draw.
        if (game.Results.Count != 0 && winningSelections.Count != numbersToDraw)
        {
            return new Result<Game>
            {
                Status = ResultStatus.ServerError,
                Messages = [new() { Value = $"Game {game.Id} has {winningSelections.Count} usable saved results but expected {numbersToDraw}" }]
            };
        }

        return await SaveResultAsync(game, winningSelections, resultMode, reveal: null);
    }

    /// <summary>
    /// Results a game with a provably fair draw, using the numbers drawn by <see cref="ProvablyFairDrawer"/>.
    /// Publishes the reveal (seed, beacon randomness and signature) and deletes the encrypted seed, in the same
    /// transaction as the results and prizes.
    /// </summary>
    public async Task<Result<Game>> ResultGame(Game game, DrawOutcome.Drawn drawn)
    {
        ArgumentNullException.ThrowIfNull(drawn);
        LogTraceResultGame(nameof(ResultGame), game.Id, drawn.WinningNumbers);

        if (ValidateCanResult(game) is { } invalid) return invalid;

        if (game.Draw is null)
        {
            return new Result<Game>
            {
                Status = ResultStatus.BadRequest,
                Messages = [new() { Value = $"Game {game.Id} has no provably fair draw" }]
            };
        }

        var selectionsByNumber = game.Selections.ToDictionary(s => s.SelectionNumber);
        var missing = drawn.WinningNumbers.Where(n => !selectionsByNumber.ContainsKey(n)).ToList();
        if (missing.Count != 0 || drawn.WinningNumbers.Count != GetNumbersToDraw(game))
        {
            return new Result<Game>
            {
                Status = ResultStatus.ServerError,
                Messages = [new() { Value = $"Drawn numbers [{string.Join(", ", drawn.WinningNumbers)}] don't match game {game.Id}'s enabled selections and top prize" }]
            };
        }

        var winningSelections = drawn.WinningNumbers.Select(n => selectionsByNumber[n]).ToList();

        // A previous attempt can only have saved results if it predates resulting in a single transaction. The draw is
        // deterministic, so they must be the same numbers; if not, something has changed, and it mustn't be resulted.
        if (game.Results.Count != 0
            && !game.Results.Select(r => r.SelectionId).Order().SequenceEqual(winningSelections.Select(s => s.Id).Order()))
        {
            return new Result<Game>
            {
                Status = ResultStatus.ServerError,
                Messages = [new() { Value = $"Game {game.Id} has saved results that don't match its draw" }]
            };
        }

        return await SaveResultAsync(game, winningSelections, ResultMode.Automated, drawn.Reveal);
    }

    /// <summary>
    /// Gets the ids of games with a provably fair draw whose inputs are due to be checked (they've opened or closed
    /// since they were last checked).
    /// </summary>
    public async Task<List<Guid>> GetGameIdsToCheck() => await _repository.GetGameIdsToCheck();

    /// <summary>
    /// Gets a game, with everything needed to check its draw's inputs, if a check is still due.
    /// </summary>
    public async Task<Game?> GetGameToCheck(Guid gameId) => await _repository.GetGameToCheck(gameId);

    /// <summary>
    /// Records that a game's draw inputs passed their check: as the opening check, the closing check, or both
    /// (if both were due), depending on the current time.
    /// </summary>
    public async Task MarkInputsChecked(Game game)
    {
        var draw = game.Draw ?? throw new ArgumentException($"Game {game.Id} has no provably fair draw", nameof(game));
        var now = timeProvider.GetUtcNow().UtcDateTime;

        if (game.StartTime <= now) draw.OpenCheckedAt ??= now;
        if (game.CloseTime <= now) draw.CloseCheckedAt ??= now;

        await _repository.SaveChangesAsync();
    }

    /// <summary>
    /// Voids a game: it's never resulted, and gets no prizes. If given, the seed is revealed (and its encrypted copy
    /// deleted), so that anyone can check the game wasn't voided to discard its result.
    ///
    /// Only for the reasons in <see cref="GameVoidReason"/>, as decided by <see cref="AutomatedResultService"/>.
    /// </summary>
    /// <param name="game">The game, with its draw and secret loaded.</param>
    /// <param name="reason">Why it's voided.</param>
    /// <param name="revealedSeed">The seed as lowercase hex, or null if it can't be decrypted.</param>
    public async Task<Result<Game>> VoidGame(Game game, GameVoidReason reason, string? revealedSeed)
    {
        if (game.ResultedAt is not null || game.VoidedAt is not null)
        {
            return new Result<Game>
            {
                Status = ResultStatus.BadRequest,
                Messages = [new() { Value = $"Game {game.Id} has already been {(game.ResultedAt is not null ? "resulted" : "voided")}" }]
            };
        }

        game.VoidedAt = timeProvider.GetUtcNow().UtcDateTime;
        game.VoidReason = reason;

        if (revealedSeed is not null && game.Draw is { } draw)
        {
            draw.RevealedSeed = revealedSeed;
            if (draw.Secret is not null)
            {
                _repository.RemoveDrawSecret(draw.Secret);
            }
        }

        await _repository.SaveChangesAsync();

        return new Result<Game>
        {
            Status = ResultStatus.Ok,
            Value = game
        };
    }

    /// <summary>
    /// Checks the game is waiting to be resulted. Returns the error to return if not, otherwise null.
    /// </summary>
    private Result<Game>? ValidateCanResult(Game game)
    {
        var gameStatus = game.GetGameStatus(timeProvider.GetUtcNow());
        return gameStatus == GameStatus.Closed
            ? null
            : new Result<Game>
            {
                Status = ResultStatus.BadRequest,
                Messages = [new() { Value = $"Unable to result game {game.Id} while its in a {gameStatus} state" }]
            };
    }

    private static int GetNumbersToDraw(Game game)
        => game.Prizes.Find(p => p.Position == 1)?.NumberMatchCount
            ?? throw new Exception($"Game {game.Id} does not have a prize for position 1");

    /// <summary>
    /// Saves the results, assigns the prizes, publishes the reveal (if any, deleting the encrypted seed), and marks
    /// the game as resulted, all in one transaction: either the game is fully resulted, or nothing is saved.
    /// </summary>
    private async Task<Result<Game>> SaveResultAsync(
        Game game, List<GameSelection> winningSelections, ResultMode resultMode, DrawReveal? reveal)
    {
        LogWinningNumbers(game.Id, winningSelections.Select(s => s.SelectionNumber));

        await using var transaction = await _repository.BeginTransactionAsync();

        var serviceUserId = await _repository.GetServiceUserId();

        // Store the winning numbers as game results, unless a previous attempt already did (before resulting was
        // done in one transaction, a failure between drawing and assigning prizes left them behind).
        // Only a provably fair draw has a meaningful order: winningSelections is then in draw order.
        int? DrawPosition(Guid selectionId)
            => reveal is null ? null : winningSelections.FindIndex(s => s.Id == selectionId) + 1;

        if (game.Results.Count == 0)
        {
            game.Results = [..winningSelections.Select(s => new GameResult
            {
                GameId = game.Id,
                SelectionId = s.Id,
                CreatedById = serviceUserId,
                ResultMode = resultMode,
                DrawPosition = DrawPosition(s.Id),
            })];

            await _repository.SaveChangesAsync();
        }
        else if (reveal is not null)
        {
            // Results saved by an earlier attempt (already checked to be the drawn numbers) may predate draw positions.
            game.Results.ForEach(r => r.DrawPosition = DrawPosition(r.SelectionId));
        }

        await AssignPrizes(game.Id, winningSelections, serviceUserId);

        if (reveal is not null)
        {
            var draw = game.Draw ?? throw new InvalidOperationException($"Game {game.Id} has a reveal but no draw");
            draw.RevealedSeed = reveal.Seed;
            draw.BeaconRandomness = reveal.BeaconRandomness;
            draw.BeaconSignature = reveal.BeaconSignature;

            // The seed is now public, so its encrypted copy is no longer needed.
            if (draw.Secret is not null)
            {
                _repository.RemoveDrawSecret(draw.Secret);
            }
        }

        game.ResultedAt = timeProvider.GetUtcNow().UtcDateTime;

        await _repository.SaveChangesAsync();
        await transaction.CommitAsync();

        return new Result<Game>
        {
            Status = ResultStatus.Ok,
            Value = game
        };
    }

    private static IEnumerable<GameSelection> GetWinningSelections(Game game, IEnumerable<int> winningNumbers, int numbersToDraw)
    {
        // game may have already been resulted but failed during prize allocation. 
        // if we already have results, grab the corresponding selections.
        if (game.Results.Count != 0)
        {
            return game.Selections
                .Where(gs => game.Results.Any(r => r.SelectionId == gs.Id));
        }

        return winningNumbers.Any()
            ? game.Selections.Where(gs => winningNumbers.Contains(gs.SelectionNumber))
            : Rng.TakeRandom(game.Selections, numbersToDraw);
    }

    private async Task AssignPrizes(Guid gameId, IEnumerable<GameSelection> winningSelections, Guid serviceUserId)
    {
        // Determine the entries who have won prizes.
        // We'll get a list of back with an item for each prize, along with the 
        // entries who have won that prize (if any)
        var prizeWinners = await _repository.GetPrizeWinners(gameId, winningSelections.Select(s => s.Id));

        var entryPrizes = new List<EntryPrize>();
        // Cycle through the prizes and process the winners
        foreach (var (gamePrize, winningEntries) in prizeWinners)
        {
            // If there's no winners for this prize, move on
            if (!winningEntries.Any())
            {
                LogNoPrizesWon(gamePrize.Position, gamePrize.GameId);
                continue;
            }

            LogPrizesWon(
                winningEntries.Count(),
                gamePrize.Position,
                gamePrize.GameId,
                winningEntries.Select(e => $"player {e.CreatedById} entry {e.Id}"));

            // Construct the entry prizes that link a game prize to a player
            entryPrizes.AddRange(winningEntries.Select(we => new EntryPrize
            {
                GamePrizeId = gamePrize.Id,
                EntryId = we.Id,
                CreatedById = serviceUserId
            }));
        }

        // Store the entry prizes
        await _repository.AddEntryPrizes(entryPrizes);
    }
}