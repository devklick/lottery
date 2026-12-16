namespace Lottery.DB.Entities.Dbo;

/// <summary>
/// Why a game was voided. These are the only reasons a game can be voided once players can enter it (see "Operator
/// commitments" in docs/provably-fair.md), and none of them depends on the result or the entries.
///
/// Values are persisted (as integers), and names are published (by the API): never change, reorder or remove a member,
/// or change its value.
/// This enum must not be mapped as a PostgreSQL enum.
/// </summary>
public enum GameVoidReason
{
    /// <summary>
    /// The draw's inputs failed the check made when the game opened or closed: the seed couldn't be decrypted, or
    /// didn't match the commitment, or the game's configuration couldn't be drawn.
    /// </summary>
    InputsCheckFailed = 1,

    /// <summary>
    /// The beacon round couldn't be fetched and verified within 7 days of the draw time.
    /// </summary>
    BeaconUnavailable = 2,

    /// <summary>
    /// The draw's inputs failed the check made at draw time, having passed it when the game opened and closed: a sign
    /// of corruption or tampering since.
    /// </summary>
    DrawCheckFailed = 3,
}
