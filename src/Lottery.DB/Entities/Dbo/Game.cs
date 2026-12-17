using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

using Lottery.DB.Entities.Base;

namespace Lottery.DB.Entities.Dbo;

// TODO; Consider indexing on dates to allow searching for active games

[Table(nameof(Game), Schema = nameof(Dbo))]
/// <summary>
/// An entity representing a scheduled game which players can enter into.
/// </summary>
public class Game : EntityObject
{
    /// <summary>
    /// The date and time that the game starts. This is the earliest possible 
    /// time that players can submit their entries into the game.
    /// </summary>
    [Required]
    public required DateTime StartTime { get; set; }

    /// <summary>
    /// The date and time that entries will no longer be accepted. 
    /// This date is expected to be on or shortly before the <see cref="DrawTime"/>.
    /// </summary>
    [Required]
    public required DateTime CloseTime { get; set; }

    /// <summary>
    /// The date and time that the results will be drawn. 
    /// Players can enter the game up until this time.
    /// </summary>
    [Required]
    public required DateTime DrawTime { get; set; }

    /// <summary>
    /// The date and time at which the game was resulted.
    /// If the game has not yet been resulted, this will be null.
    /// </summary>
    public DateTime? ResultedAt { get; set; }

    /// <summary>
    /// When the game was voided, or null if it hasn't been. A voided game is never resulted, and gets no prizes.
    /// Only possible for the reasons in <see cref="GameVoidReason"/> (see "Operator commitments" in
    /// docs/provably-fair.md). Published with the game.
    /// </summary>
    public DateTime? VoidedAt { get; set; }

    /// <summary>
    /// Why the game was voided, or null if it hasn't been. Published with the game.
    /// </summary>
    public GameVoidReason? VoidReason { get; set; }

    /// <summary>
    /// The name allocated to the game.
    /// </summary>
    [Required, StringLength(64)]
    public required string Name { get; set; }

    /// <summary>
    /// The count of numbers that players have to select
    /// when submitting their entry to the game.
    /// 
    /// This is the same count of numbers that are draw
    /// when the game is resulted.
    /// </summary>
    [Required]
    public required int SelectionsRequiredForEntry { get; set; }

    [Required]
    public required int MaxEntriesPerPlayer { get; set; }

    #region Navigation Properties
    /// <summary>
    /// The selections linked to the game. 
    /// 
    /// These are the possible selections that players can make
    /// when submitting their entry.
    /// </summary>
    public List<GameSelection> Selections { get; set; } = [];

    /// <summary>
    /// The possible prizes that can be won in this game.
    /// </summary>
    public List<GamePrize> Prizes { get; set; } = [];

    /// <summary>
    /// The entries that were submitted against this game.
    /// </summary>
    public List<Entry> Entries { get; set; } = [];

    public List<GameResult> Results { get; set; } = [];

    /// <summary>
    /// The inputs to the game's provably fair draw.
    ///
    /// Null for games created before provably fair resulting, or if not included
    /// in the query fetching the game.
    /// </summary>
    public GameDraw? Draw { get; set; }

    #endregion

    #region Helpers
    /// <summary>
    /// Determines what state the game is in at the given time.
    ///
    /// Pass the current time from the app's <see cref="TimeProvider"/>, rather
    /// than <see cref="DateTime.UtcNow"/>, so that every component (and test)
    /// agrees on what "now" is.
    /// </summary>
    public GameStatus GetGameStatus(DateTimeOffset utcNow)
    {
        var now = utcNow.UtcDateTime;

        if (VoidedAt.HasValue) return GameStatus.Voided;
        if (ResultedAt.HasValue) return GameStatus.Resulted;
        if (StartTime > now) return GameStatus.Future;
        if (DrawTime > now) return GameStatus.Open;
        return GameStatus.Closed;
    }
    #endregion
}