using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Lottery.DB.Entities.Dbo;

[Table(nameof(GameDrawSecret), Schema = nameof(Dbo))]
/// <summary>
/// The secret part of a <see cref="GameDraw"/>: the encrypted seed.
///
/// Kept apart from <see cref="GameDraw"/> so that database permissions can restrict it more tightly
/// (see <c>DatabaseUsers</c> in Lottery.DB.Bootstrap):
/// <list type="bullet">
///   <item>The API can create, replace and delete secrets, but can't read the seed.</item>
///   <item>The resulting service can read the seed, and delete the secret once the seed is revealed.</item>
/// </list>
///
/// Deliberately doesn't extend <c>EntityObject</c> and has no database-generated columns: EF reads
/// generated values back after an insert, which would need read permission on them.
/// Because the API can't read <see cref="EncryptedSeed"/>, it must never load this entity; it changes
/// it by inserting, or with <c>ExecuteUpdate</c> / <c>ExecuteDelete</c> filtered on <see cref="GameId"/>.
/// </summary>
public class GameDrawSecret
{
    /// <summary>
    /// The primary key of the game that this secret belongs to. Also the foreign key to
    /// <see cref="GameDraw.GameId"/> (configured in <c>LotteryDBContext</c>), so a secret can only
    /// exist for a draw. Always set by the app.
    /// </summary>
    [Key, DatabaseGenerated(DatabaseGeneratedOption.None)]
    public required Guid GameId { get; set; }

    /// <summary>
    /// The secret seed, encrypted at rest. Set when the game is created.
    ///
    /// Must never be exposed. Only the resulting service decrypts it, at draw time.
    /// Once the draw has happened, the plain seed is available in <see cref="GameDraw.RevealedSeed"/>,
    /// and this secret can be deleted.
    /// </summary>
    [Required]
    public required byte[] EncryptedSeed { get; set; }

    /// <summary>
    /// Identifies the key pair <see cref="EncryptedSeed"/> was encrypted with: the SHA-256 fingerprint of the
    /// public key, as lowercase hex (see <c>Lottery.Resulting.ProvablyFair.Encryption.SeedEncryptor.KeyId</c>).
    ///
    /// Lets the resulting service pick the matching private key, so that keys can be rotated: seeds encrypted
    /// with an old key can still be decrypted while the resulting service holds that key.
    /// Always set and changed together with <see cref="EncryptedSeed"/>.
    /// </summary>
    [Required, StringLength(64)]
    public required string KeyId { get; set; }

    #region Navigation Properties
    /// <summary>
    /// The draw that this secret belongs to.
    ///
    /// Although this will always exist, it may be null if the query
    /// fetching the secret does not include it.
    /// </summary>
    public GameDraw Draw { get; set; } = default!;
    #endregion
}
