using System.Security.Claims;

using Lottery.Api.Mappings;
using Lottery.Api.Models.Game.Create;
using Lottery.Api.Models.Game.Edit;
using Lottery.Api.Models.Game.Get;
using Lottery.Api.Models.Game.Result;
using Lottery.Api.Models.Game.Search;
using Lottery.Api.Repositories.Game;
using Lottery.Api.Repositories.Game.Filters;
using Lottery.Common.Models;
using Lottery.DB.Entities.Dbo;
using Lottery.DB.Entities.Idt;
using Lottery.DB.Entities.Ref;
using Lottery.Resulting;
using Lottery.Resulting.ProvablyFair;

namespace Lottery.Api.Services;

public class GameService(
    GameRepository gameRepository,
    UserService userService,
    ResultService resultService,
    TimeProvider timeProvider,
    GameDrawFactory gameDrawFactory)
{
    public async Task<Result<CreateGameResponse>> CreateGame(CreateGameRequest request)
    {
        var userResult = await userService.GetCurrentUser();

        if (!userResult.Success)
        {
            return userResult.ChangeValue<CreateGameResponse>();
        }
        var userId = userResult.Value.Id;

        var entity = request.Body.ToGame();
        entity.CreatedById = userId;

        for (int i = 1; i <= request.Body.MaxSelections; i++)
        {
            entity.Selections.Add(new GameSelection
            {
                SelectionNumber = i,
                CreatedById = entity.CreatedById,
                State = entity.State,
            });
        }

        entity.Prizes.ForEach(p =>
        {
            p.CreatedById = entity.CreatedById;
            p.State = entity.State;
        });

        // The game's id is assigned when it's mapped (ToGame), so the draw can commit to it before it's saved.
        entity.Draw = gameDrawFactory.Create(entity.Id, entity.DrawTime);
        entity.Draw.CreatedById = entity.CreatedById;

        var game = await gameRepository.CreateGame(entity);

        return new Result<CreateGameResponse>
        {
            Status = ResultStatus.Ok,
            Value = game.ToCreateGameResponse()
        };
    }

    public async Task<Result<SearchGamesResponse>> SearchGames(SearchGamesRequest request)
    {

        var (games, total) = await gameRepository.SearchGames(
            request.Query.Page,
            request.Query.Limit,
            gamesFilter: new SearchGames.GamesFilter
            {
                Name = request.Query.Name,
                GameStatus = request.Query.GameStatus,
                SortBy = new SearchGames.GamesSorting()
                {
                    Column = (SearchGames.SortCriteria)request.Query.SortBy,
                    Direction = (DB.Repository.Common.SortDirection)request.Query.SortDirection
                },
            },
            selectionsFilter: new SearchGames.SelectionsFilter
            {
                Include = true,
                State = ItemState.Enabled,
            },
            prizesFilter: new SearchGames.PrizesFilter
            {
                Include = true,
                State = ItemState.Enabled,
            },
            resultsFilter: new SearchGames.ResultsFilter
            {
                Include = true,
                State = ItemState.Enabled,
            });

        return new Result<SearchGamesResponse>
        {
            Status = ResultStatus.Ok,
            Value = new SearchGamesResponse
            {
                Items = games.Select(g => g.ToSearchGamesResponseItem(timeProvider.GetUtcNow())),
                Limit = request.Query.Limit,
                Page = request.Query.Page,
                Total = total,
            }
        };
    }

    public async Task<Result<GetGameResponse>> GetGame(GetGameRequest request)
    {
        var game = await gameRepository.GetGame(request.Route.Id,
            selectionsFilter: new()
            {
                Include = true,
                State = ItemState.Enabled,
            }, prizesFilter: new()
            {
                Include = true,
                State = ItemState.Enabled
            }, resultsFilter: new()
            {
                Include = true,
                State = ItemState.Enabled
            },
            drawFilter: new()
            {
                Include = true
            });

        return game == null
            ? new Result<GetGameResponse>
            {
                Status = ResultStatus.NotFound,
                Messages = [new() { Value = "Game not found" }]
            }
            : new Result<GetGameResponse>
            {
                Status = ResultStatus.Ok,
                Value = game.ToGetGameResponse(timeProvider.GetUtcNow())
            };
    }

    public async Task<Result<EditGameResponse>> EditGame(EditGameRequest request, ClaimsPrincipal user)
    {
        // TODO: Clean this method up, split into smaller methods
        var userIdResult = userService.GetUserId(user);
        if (userIdResult.Status != ResultStatus.Ok)
        {
            return new Result<EditGameResponse>
            {
                Messages = userIdResult.Messages,
                Status = userIdResult.Status
            };
        }

        var current = await gameRepository.GetGame(request.Route.Id,
            selectionsFilter: new()
            {
                Include = true,
            },
            prizesFilter: new()
            {
                Include = true,
            },
            resultsFilter: new()
            {
                Include = true,
                State = ItemState.Enabled
            },
            drawFilter: new()
            {
                Include = true
            });

        if (current == null) return new Result<EditGameResponse>
        {
            Status = ResultStatus.NotFound,
            Messages = [new() { Value = "Game not found" }]
        };

        var currentStatus = current.GetGameStatus(timeProvider.GetUtcNow());
        if (currentStatus == GameStatus.Voided)
        {
            return new Result<EditGameResponse>
            {
                Status = ResultStatus.BadRequest,
                Messages = [new() { Value = "A voided game cannot be edited" }]
            };
        }

        // The prizes decide how many numbers are drawn (the top prize's match count), so are an input to the draw: once
        // players can enter, they're fixed, like the selections.
        var currentPrizes = current.Prizes
            .Where(p => p.State == ItemState.Enabled)
            .Select(p => (p.Position, p.NumberMatchCount))
            .Order();
        var requestedPrizes = request.Body.Prizes.Select(p => (p.Position, p.NumberMatchCount)).Order();

        // The following changes can only be applied when the game is in a future state
        var requireFutureGame = request.Body.Name != current.Name
            || request.Body.CloseTime != current.CloseTime
            || request.Body.DrawTime != current.DrawTime
            || request.Body.MaxSelections != current.Selections.Count
            || request.Body.SelectionsRequiredForEntry != current.SelectionsRequiredForEntry
            || request.Body.StartTime != current.StartTime
            || !currentPrizes.SequenceEqual(requestedPrizes);

        if (requireFutureGame && currentStatus != GameStatus.Future)
        {
            return new Result<EditGameResponse>
            {
                Status = ResultStatus.BadRequest,
                Messages = [new() { Value = $"The specified changes cannot be applied while the game is in the {currentStatus} state" }]
            };
        }

        // Checked before applying the request: entity and current are the same object, so afterwards they'd match.
        var drawTimeChanged = request.Body.DrawTime != current.DrawTime;

        var entity = current;
        request.Body.ApplyTo(entity);


        var enabledSelectionsCount = entity.Selections.Count(s => s.State == ItemState.Enabled);
        // Remove any selections that are no longer required
        if (request.Body.MaxSelections < enabledSelectionsCount)
        {
            entity.Selections.ForEach(selection =>
            {
                if (selection.SelectionNumber > request.Body.MaxSelections)
                {
                    selection.State = ItemState.Disabled;
                }
            });
        }
        // Add any new selections that are required
        else if (request.Body.MaxSelections > enabledSelectionsCount)
        {
            // map the selections by selectionId. We may be able to re-enable some that are disabled
            var keyedSelections = entity.Selections.ToDictionary(key => key.SelectionNumber, value => value);

            for (var selectionNumber = enabledSelectionsCount + 1; selectionNumber <= request.Body.MaxSelections; selectionNumber++)
            {
                // If it exists, enable it
                if (keyedSelections.TryGetValue(selectionNumber, out GameSelection? selection))
                {
                    selection.State = ItemState.Enabled;
                }
                // Otherwise add it
                else entity.Selections.Add(new GameSelection
                {
                    SelectionNumber = selectionNumber,
                    CreatedById = userIdResult.Value
                });

            }
        }

        var keyedPrizes = entity.Prizes.ToDictionary(key => key.Position, value => value);
        var keyedReqPrizes = request.Body.Prizes.ToDictionary(key => key.Position, value => value);

        // For each prize that already exists
        foreach (var prize in entity.Prizes)
        {
            // if it exists on the request, update it and enable it
            if (keyedReqPrizes.TryGetValue(prize.Position, out var reqPrize))
            {
                prize.State = ItemState.Enabled;
                prize.NumberMatchCount = reqPrize.NumberMatchCount;
            }
            // otherwise, disable it.
            else prize.State = ItemState.Disabled;
        }

        // for each prize in the request
        foreach (var reqPrize in request.Body.Prizes)
        {
            // If it exists on the entity, update it and enable it
            if (keyedPrizes.TryGetValue(reqPrize.Position, out var entityPrize))
            {
                entityPrize.State = ItemState.Enabled;
                entityPrize.NumberMatchCount = reqPrize.NumberMatchCount;
            }
            // Otherwise add it
            else entity.Prizes.Add(new GamePrize
            {
                GameId = entity.Id,
                Position = reqPrize.Position,
                NumberMatchCount = reqPrize.NumberMatchCount
            });
        }

        // The draw uses the first beacon round at or after the draw time, so a new draw time means a new round.
        // Only possible while the game is in the future (checked above), before anyone has entered. The seed and
        // commitment don't change. Legacy games have no draw.
        if (drawTimeChanged && entity.Draw is not null)
        {
            entity.Draw.BeaconRound = GameDrawFactory.RecalculateBeaconRound(entity.Draw, entity.DrawTime);
        }

        await gameRepository.UpdateGame(entity);

        await gameRepository.SaveChangesAsync();

        // Only include enabled selections in the response
        entity.Selections = entity.Selections.Where(s => s.State == ItemState.Enabled).ToList();

        return new Result<EditGameResponse>
        {
            Status = ResultStatus.Ok,
            Value = entity.ToEditGameResponse(timeProvider.GetUtcNow())
        };
    }

    public async Task<Result<ResultGameResponse>> ResultGame(ResultGameRequest request)
    {
        var game = await gameRepository.GetGame(request.Route.GameId,
            prizesFilter: new() { Include = true, State = ItemState.Enabled },
            selectionsFilter: new() { Include = true, State = ItemState.Enabled },
            resultsFilter: new() { Include = true, State = ItemState.Enabled },
            // Needed so ResultService can refuse to draw a provably fair game with the legacy RNG.
            drawFilter: new() { Include = true }
        );
        if (game == null)
        {
            return new Result<ResultGameResponse>
            {
                Status = ResultStatus.NotFound,
                Messages = [new() { Value = "Game not found" }]
            };
        }

        var result = await resultService.ResultGame(game, request.Body.WinningSelections.Select(ws => ws.SelectionNumber));

        if (result.Status != ResultStatus.Ok)
        {
            return new Result<ResultGameResponse>
            {
                Messages = result.Messages,
                Status = result.Status,
            };
        }

        return new Result<ResultGameResponse>
        {
            Status = ResultStatus.Ok,
            Value = new ResultGameResponse()
        };
    }
}
