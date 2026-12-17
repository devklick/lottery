namespace Lottery.DB.Entities.Dbo;

/// <summary>
/// Identifies the algorithm used for a game's provably fair draw (see <see cref="GameDraw"/>).
///
/// Each version fixes everything needed to verify a draw: the randomness beacon (provider and specific
/// network), how the beacon round is chosen, how the commitment is calculated, and how the winning
/// numbers are derived. The full specification of each version is published in docs/provably-fair.md,
/// and its parameters are defined in code by <c>Lottery.Resulting.ProvablyFair.DrawAlgorithms</c>.
///
/// Values are persisted (as integers) and published, so existing draws must remain verifiable forever:
/// <list type="bullet">
/// <item>never change, reorder or remove a member, or change its value;</item>
/// <item>any change to the algorithm, however small, requires a new member;</item>
/// <item>when a version is no longer used for new games, keep the member and document that it's retired.</item>
/// </list>
///
/// This enum must not be mapped as a PostgreSQL enum: the stored value is the published version number.
/// </summary>
public enum DrawAlgorithmVersion
{
    /// <summary>
    /// <para>
    /// Beacon: drand quicknet. The round used is the first round at or after the game's draw time.
    /// </para>
    /// <para>
    /// Commitment: SHA-256(gameId ‖ seed), where gameId is the UTF-8 bytes of the lowercase
    /// "D"-formatted game id, and seed is 32 random bytes.
    /// </para>
    /// <para>
    /// Draw: key = HMAC-SHA256(seed, beacon randomness ‖ gameId); a counter-based HMAC-SHA256 stream
    /// from that key, with rejection sampling for unbiased indexes; a partial Fisher–Yates shuffle over
    /// the game's enabled selection numbers sorted ascending. The winning numbers are the first n.
    /// </para>
    /// </summary>
    V1DrandQuicknet = 1,
}
