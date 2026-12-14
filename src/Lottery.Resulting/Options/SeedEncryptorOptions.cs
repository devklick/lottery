using System.ComponentModel.DataAnnotations;

namespace Lottery.Resulting.Options;

/// <summary>
/// Options class for mapping encryption configs to. 
/// 
/// Only intended to be used by the API
/// </summary>
public class SeedEncryptorOptions
{
    public const string Name = "SeedEncryption";

    /// <summary>
    /// The path to the public key (PEM) that's used to encrypt each game's randomly generated seed
    /// at game-creation time. The seed is later decrypted with the matching private key
    /// (see <see cref="SeedDecryptorOptions.PrivateKeyPath"/>) to draw provably fair results.
    /// 
    /// The API is expected to have access to this path, as it creates the games.
    /// </summary>
    [Required]
    public string PublicKeyPath { get; set; } = string.Empty;
}