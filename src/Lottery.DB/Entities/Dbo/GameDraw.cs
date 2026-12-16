using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

using Lottery.DB.Entities.Base;

using Microsoft.EntityFrameworkCore;

namespace Lottery.DB.Entities.Dbo;

[Table(nameof(GameDraw), Schema = nameof(Dbo))]
// A game has at most one draw
[Index(nameof(GameId), IsUnique = true)]
/// <summary>
/// The inputs to a game's provably fair draw: a secret seed (stored separately, in <see cref="GameDrawSecret"/>) that is committed to when the game
/// is created, and a public randomness beacon output that does not exist until after entries close.
///
/// The draw is derived from both, so neither the operator (who knows the seed) nor anyone else
/// (who can see the beacon) can know the result in advance. After the draw the seed is revealed,
/// allowing anyone to verify the result.
///
/// Games created before provably fair resulting have no draw.
/// </summary>
public class GameDraw : EntityObject
{
    /// <summary>
    /// The primary key of the game that this draw belongs to.
    /// </summary>
    [Required]
    public required Guid GameId { get; set; }

    /// <summary>
    /// The version of the published algorithm used for this draw. It defines everything needed
    /// to verify the draw: how the commitment is calculated, exactly which beacon is used (the
    /// provider and the specific network, e.g. drand's quicknet chain), how <see cref="BeaconRound"/>
    /// is interpreted, and how the winning numbers are derived from the seed and beacon randomness.
    ///
    /// Any change to any of those means a new version, so that existing draws remain verifiable.
    /// </summary>
    [Required]
    public required DrawAlgorithmVersion AlgorithmVersion { get; set; }

    /// <summary>
    /// The public commitment to the secret seed: a hash of the game id and the seed, as lowercase hex.
    /// Published when the game is created.
    ///
    /// Proves the seed was chosen before entries were made and was not changed afterwards:
    /// once <see cref="RevealedSeed"/> is published, anyone can recompute this hash and compare.
    /// </summary>
    [Required, StringLength(64)]
    public required string Commitment { get; set; }

    /// <summary>
    /// Identifies which output of the beacon (defined by <see cref="AlgorithmVersion"/>) the draw
    /// uses, in the form defined by that version. For drand, this is the round number: the first round
    /// at or after the game's draw time.
    ///
    /// Fixed when the game is created (and recalculated if the draw time is edited while the game
    /// is in the future), so that the draw can't be made against a different, more favourable output.
    /// Stored as a string so that other beacons, with other identifier formats, can be supported.
    /// </summary>
    [Required, StringLength(64)]
    public required string BeaconRound { get; set; }

    /// <summary>
    /// The secret seed, as lowercase hex. Null until the draw has happened, then published so that
    /// anyone can check it against <see cref="Commitment"/> and recompute the draw.
    /// </summary>
    [StringLength(64)]
    public string? RevealedSeed { get; set; }

    /// <summary>
    /// The beacon's random value for <see cref="BeaconRound"/>, as lowercase hex.
    /// Null until the draw has happened. This is the value combined with the seed to derive the
    /// winning numbers.
    ///
    /// For drand, this is the SHA-256 hash of <see cref="BeaconSignature"/>.
    /// </summary>
    [StringLength(64)]
    public string? BeaconRandomness { get; set; }

    /// <summary>
    /// The beacon's signature over <see cref="BeaconRound"/>, as lowercase hex.
    /// Null until the draw has happened, or if the beacon does not sign its output.
    ///
    /// Lets anyone verify, using the beacon's public key, that <see cref="BeaconRandomness"/>
    /// genuinely came from the beacon rather than being chosen by the operator.
    /// Its length depends on the beacon, so is not fixed.
    /// </summary>
    [StringLength(512)]
    public string? BeaconSignature { get; set; }

    /// <summary>
    /// When the draw's inputs (the seed against the commitment, and the game's configuration) were checked after the
    /// game opened. Null until then. A game that fails the check is voided.
    /// </summary>
    public DateTime? OpenCheckedAt { get; set; }

    /// <summary>
    /// When the draw's inputs were checked after the game closed. Null until then. A game that fails the check is
    /// voided.
    /// </summary>
    public DateTime? CloseCheckedAt { get; set; }

    #region Navigation Properties
    /// <summary>
    /// The game that this draw belongs to.
    ///
    /// Although this will always exist, it may be null if the query
    /// fetching the draw does not include it.
    /// </summary>
    public Game Game { get; set; } = default!;

    /// <summary>
    /// The encrypted seed for this draw (see <see cref="GameDrawSecret"/>).
    ///
    /// Only the resulting service can read it: the API must never include it in a query.
    /// Null once the seed has been revealed and the secret deleted, or if not included in the query.
    /// </summary>
    public GameDrawSecret? Secret { get; set; }
    #endregion
}
