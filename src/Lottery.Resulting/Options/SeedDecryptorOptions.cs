using System.ComponentModel.DataAnnotations;

namespace Lottery.Resulting.Options;

/// <summary>
/// Options class for mapping decryption configs to. 
/// 
/// Only intended to be used by the ResultService
/// </summary>
public class SeedDecryptorOptions
{
    public const string Name = "SeedEncryption";

    /// <summary>
    /// The path to the private key (PEM) that's used to decrypt each game's seed at the point of
    /// drawing the results. The seed was encrypted with the matching public key
    /// (see <see cref="SeedEncryptorOptions.PublicKeyPath"/>) when the game was created.
    /// 
    /// Only the ResultService is expected to have access to this.
    /// </summary>
    [Required]
    public string PrivateKeyPath { get; set; } = string.Empty;
}