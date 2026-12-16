using System.Text.Json.Serialization;

using Lottery.DB.Entities.Dbo;
using Lottery.DB.Entities.Ref;

namespace Lottery.Api.Models.Game.Get;

public class GetGameResponse
{
    public required Guid Id { get; set; }
    public required DateTime StartTime { get; set; }
    public required DateTime CloseTime { get; set; }
    public required DateTime DrawTime { get; set; }
    public required DateTime? ResultedAt { get; set; }

    // When and why the game was voided, if it was (see "Operator commitments" in docs/provably-fair.md).
    public DateTime? VoidedAt { get; set; }
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public GameVoidReason? VoidReason { get; set; }
    public required string Name { get; set; }
    public required int SelectionsRequiredForEntry { get; set; }
    public required int MaxEntriesPerPlayer { get; set; }
    public required GameStatus GameStatus { get; set; }
    public required ItemState State { get; set; }
    public List<Selection> Selections { get; set; } = [];
    public List<Prize> Prizes { get; set; } = [];
    public List<Result> Results { get; set; } = [];

    // Not available for games created before provably fair implementation was added
    public ProvablyFairDraw? ProvablyFair { get; set; }

    public class Selection
    {
        public required Guid Id { get; set; }
        public required int SelectionNumber { get; set; }
    }

    public class Prize
    {
        public required Guid Id { get; set; }
        public required int Position { get; set; }
        public required int NumberMatchCount { get; set; }
    }

    public class Result
    {
        public Guid Id { get; set; }
        public Guid SelectionId { get; set; }
        public int SelectionNumber { get; set; }

        // The position (from 1) the number was drawn at by the provably fair draw. Null for legacy and manual results.
        public int? DrawPosition { get; set; }
    }

    public class ProvablyFairDraw
    {
        public required string Commitment { get; set; }
        public required string BeaconRound { get; set; }
        public required DateTime BeaconPublishTime { get; set; }
        public required int AlgorithmVersion { get; set; }

        // The following properties are only available after the draw has taken place
        public string? RevealedSeed { get; set; }
        public string? BeaconRandomness { get; set; }
        public string? BeaconSignature { get; set; }
    }
}