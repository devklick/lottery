using Lottery.Common.Models;
using Lottery.DB.Entities.Dbo;
using Lottery.Resulting.Options;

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

    public async Task<IEnumerable<Game>> GetGamesToResult()
    {
        _logger.LogTrace(nameof(GetGamesToResult));
        var games = await _repository.GetGamesToResult();
        LogGamesFound(games.Count);
        return games;
    }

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

        var gameStatus = game.GetGameStatus(timeProvider.GetUtcNow());
        if (gameStatus != GameStatus.Closed)
        {
            return new Result<Game>
            {
                Status = ResultStatus.BadRequest,
                Messages = [new() { Value = $"Unable to result game {game.Id} while its in a {gameStatus} state" }]
            };
        }

        // Determine how many numbers need to be picked
        var numbersToDraw = game.Prizes.Find(p => p.Position == 1)?.NumberMatchCount
            ?? throw new Exception($"Game {game.Id} does not have a prize for position 1");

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

        var winningSelectionNumbers = winningSelections.Select(s => s.SelectionNumber);
        LogWinningNumbers(game.Id, winningSelectionNumbers);


        var serviceUserId = await _repository.GetServiceUserId();

        // Store the winning numbers as game results
        // Only do this if there are not yet any results. 
        // This allows us to re-process anything where an error previously
        // occurred between drawing the numbers but not assigning prizes to the winners.
        if (game.Results.Count == 0)
        {
            game.Results = [..winningSelections.Select(s => new GameResult
            {
                GameId = game.Id,
                SelectionId = s.Id,
                CreatedById = serviceUserId,
                ResultMode = resultMode
            })];

            // Save the results at this point
            await _repository.SaveChangesAsync();
        }

        await AssignPrizes(game.Id, winningSelections, serviceUserId);

        game.ResultedAt = timeProvider.GetUtcNow().UtcDateTime;

        await _repository.SaveChangesAsync();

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