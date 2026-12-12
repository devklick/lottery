using Lottery.Api.Models.Entry.Create;
using Lottery.Api.Models.Entry.Search;
using Lottery.DB.Entities.Dbo;

namespace Lottery.Api.Mappings;

public static class EntryMappings
{
    /// <summary>
    /// Maps the request onto a new entry. Selections are not mapped, as they
    /// need to be resolved against the game's selections by the caller.
    /// </summary>
    public static Entry ToEntry(this CreateEntryRequestBody body) => new()
    {
        Id = Guid.NewGuid(),
        GameId = body.GameId,
    };

    public static SearchEntriesResponseItem ToSearchEntriesResponseItem(this Entry entry) => new()
    {
        Id = entry.Id,
        GameId = entry.GameId,
        Selections = [.. entry.Selections.Select(s => new SearchEntriesResponseItem.Selection
        {
            Id = s.Id,
            SelectionNumber = s.GameSelection?.SelectionNumber ?? 0,
        })],
        Prize = entry.Prize == null ? null : new SearchEntriesResponseItem.EntryPrize
        {
            Id = entry.Prize.Id,
            Position = entry.Prize.GamePrize?.Position ?? 0,
            NumberMatchCount = entry.Prize.GamePrize?.NumberMatchCount ?? 0,
        },
    };
}
