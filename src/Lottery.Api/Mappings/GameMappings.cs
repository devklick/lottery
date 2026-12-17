using Lottery.Api.Models.Game.Create;
using Lottery.Api.Models.Game.Edit;
using Lottery.Api.Models.Game.Get;
using Lottery.Api.Models.Game.Search;
using Lottery.DB.Entities.Dbo;
using Lottery.Resulting.ProvablyFair;

namespace Lottery.Api.Mappings;

public static class GameMappings
{
    #region Create
    public static Game ToGame(this CreateGameRequestBody body)
    {
        var game = new Game
        {
            Id = Guid.NewGuid(),
            StartTime = body.StartTime,
            CloseTime = body.CloseTime,
            DrawTime = body.DrawTime,
            Name = body.Name,
            State = body.State,
            SelectionsRequiredForEntry = body.SelectionsRequiredForEntry,
            MaxEntriesPerPlayer = body.MaxEntriesPerPlayer,
        };

        game.Prizes = [.. body.Prizes.Select(p => new GamePrize
        {
            GameId = game.Id,
            Position = p.Position,
            NumberMatchCount = p.NumberMatchCount,
        })];

        return game;
    }

    public static CreateGameResponse ToCreateGameResponse(this Game game) => new()
    {
        Id = game.Id,
        StartTime = game.StartTime,
        CloseTime = game.CloseTime,
        DrawTime = game.DrawTime,
        Name = game.Name,
        SelectionsRequiredForEntry = game.SelectionsRequiredForEntry,
        Selections = [.. game.Selections.Select(s => new CreateGameResponse.Selection
        {
            Id = s.Id,
            SelectionNumber = s.SelectionNumber,
        })],
        Prizes = [.. game.Prizes.Select(p => new CreateGameResponse.Prize
        {
            Id = p.Id,
            Position = p.Position,
            NumberMatchCount = p.NumberMatchCount,
        })],
    };
    #endregion

    #region Get
    public static SearchGamesResponseItem ToSearchGamesResponseItem(this Game game, DateTimeOffset utcNow) => new()
    {
        Id = game.Id,
        Name = game.Name,
        StartTime = game.StartTime,
        CloseTime = game.CloseTime,
        DrawTime = game.DrawTime,
        SelectionsRequiredForEntry = game.SelectionsRequiredForEntry,
        GameStatus = game.GetGameStatus(utcNow),
        Selections = [.. game.Selections.Select(s => new SearchGamesResponseItem.Selection
        {
            Id = s.Id,
            SelectionNumber = s.SelectionNumber,
        })],
        Results = [.. game.Results.Select(r => new SearchGamesResponseItem.Result
        {
            Id = r.Id,
            SelectionId = r.SelectionId,
            SelectionNumber = GetSelectionNumber(r),
        })],
        Prizes = [.. game.Prizes.Select(p => new SearchGamesResponseItem.Prize
        {
            Id = p.Id,
            Position = p.Position,
            NumberMatchCount = p.NumberMatchCount,
        })],
    };

    public static GetGameResponse ToGetGameResponse(this Game game, DateTimeOffset utcNow) => new()
    {
        Id = game.Id,
        StartTime = game.StartTime,
        CloseTime = game.CloseTime,
        DrawTime = game.DrawTime,
        ResultedAt = game.ResultedAt,
        Name = game.Name,
        SelectionsRequiredForEntry = game.SelectionsRequiredForEntry,
        MaxEntriesPerPlayer = game.MaxEntriesPerPlayer,
        GameStatus = game.GetGameStatus(utcNow),
        VoidedAt = game.VoidedAt,
        VoidReason = game.VoidReason,
        State = game.State,
        Selections = [.. game.Selections.Select(s => new GetGameResponse.Selection
        {
            Id = s.Id,
            SelectionNumber = s.SelectionNumber,
        })],
        Prizes = [.. game.Prizes.Select(p => new GetGameResponse.Prize
        {
            Id = p.Id,
            Position = p.Position,
            NumberMatchCount = p.NumberMatchCount,
        })],
        // In draw order, for provably fair draws.
        Results = [.. game.Results.OrderBy(r => r.DrawPosition).Select(r => new GetGameResponse.Result
        {
            Id = r.Id,
            SelectionId = r.SelectionId,
            SelectionNumber = GetSelectionNumber(r),
            DrawPosition = r.DrawPosition,
        })],
        ProvablyFair = game.Draw?.ToProvablyFairDraw(),
    };

    public static GetGameResponse.ProvablyFairDraw ToProvablyFairDraw(this GameDraw draw) => new()
    {
        // The published version number (see docs/provably-fair.md), not the enum member's name.
        AlgorithmVersion = (int)draw.AlgorithmVersion,
        BeaconPublishTime = DrawAlgorithms.Get(draw.AlgorithmVersion).Beacon.GetRoundTime(draw.BeaconRound).UtcDateTime,
        BeaconRound = draw.BeaconRound,
        Commitment = draw.Commitment,
        BeaconRandomness = draw.BeaconRandomness,
        BeaconSignature = draw.BeaconSignature,
        RevealedSeed = draw.RevealedSeed
    };
    #endregion

    #region Edit
    /// <summary>
    /// Applies the editable values from the request onto an existing game.
    /// Prizes and selections are not touched; the caller is responsible for reconciling them.
    /// </summary>
    public static void ApplyTo(this EditGameRequestBody body, Game game)
    {
        game.StartTime = body.StartTime;
        game.CloseTime = body.CloseTime;
        game.DrawTime = body.DrawTime;
        game.Name = body.Name;
        game.SelectionsRequiredForEntry = body.SelectionsRequiredForEntry;
        game.State = body.State;
    }

    public static EditGameResponse ToEditGameResponse(this Game game, DateTimeOffset utcNow) => new()
    {
        Id = game.Id,
        StartTime = game.StartTime,
        CloseTime = game.CloseTime,
        DrawTime = game.DrawTime,
        ResultedAt = game.ResultedAt,
        Name = game.Name,
        SelectionsRequiredForEntry = game.SelectionsRequiredForEntry,
        GameStatus = game.GetGameStatus(utcNow),
        Selections = [.. game.Selections.Select(s => new EditGameResponse.Selection
        {
            Id = s.Id,
            SelectionNumber = s.SelectionNumber,
        })],
        Prizes = [.. game.Prizes.Select(p => new EditGameResponse.Prize
        {
            Id = p.Id,
            Position = p.Position,
            NumberMatchCount = p.NumberMatchCount,
        })],
        Results = [.. game.Results.Select(r => new EditGameResponse.Result
        {
            Id = r.Id,
            SelectionId = r.SelectionId,
            SelectionNumber = GetSelectionNumber(r),
        })],
    };
    #endregion

    /// <summary>
    /// The result's selection is not explicitly included by the game queries; it relies on EF
    /// fixing up the navigation from the included game selections, so it may be missing.
    /// </summary>
    private static int GetSelectionNumber(GameResult result)
        => result.Selection?.SelectionNumber ?? 0;
}
