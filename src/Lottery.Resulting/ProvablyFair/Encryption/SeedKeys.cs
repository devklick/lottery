using System.Security.Cryptography;

namespace Lottery.Resulting.ProvablyFair.Encryption;

/// <summary>
/// Rules shared by <see cref="SeedEncryptor"/> and <see cref="SeedDecryptor"/>.
/// </summary>
internal static class SeedKeys
{
    /// <summary>
    /// The minimum RSA key size, in bits. Larger keys are accepted: this is a minimum security level,
    /// to catch a key generated with a weaker size by mistake.
    /// </summary>
    public const int MinimumKeySizeBits = 3072;

    /// <summary>
    /// The length of a seed, in bytes (defined by the draw).
    /// </summary>
    public const int SeedLength = ProvablyFairDraw.SeedLength;

    /// <summary>
    /// The padding used for both encryption and decryption. Both sides must use the same.
    /// </summary>
    public static readonly RSAEncryptionPadding Padding = RSAEncryptionPadding.OaepSHA256;

    /// <summary>
    /// Throws if the key is smaller than <see cref="MinimumKeySizeBits"/>.
    /// </summary>
    public static void EnsureMinimumSize(RSA key, string paramName)
    {
        if (key.KeySize < MinimumKeySizeBits)
        {
            throw new ArgumentException(
                $"The seed encryption key must be at least {MinimumKeySizeBits} bits, but is {key.KeySize} bits.",
                paramName);
        }
    }

    /// <summary>
    /// Whether the key includes its private part.
    /// </summary>
    public static bool HasPrivateKey(RSA key)
    {
        try
        {
            key.ExportParameters(includePrivateParameters: true);
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    /// <summary>
    /// The key's identifier: the SHA-256 fingerprint of its public key (DER SubjectPublicKeyInfo), as lowercase hex.
    /// The same for a private key and its public key, so it identifies the key pair.
    ///
    /// Matches <c>openssl pkey -pubin -in public.pem -outform DER | sha256sum</c>.
    /// </summary>
    public static string GetKeyId(RSA key)
        => Convert.ToHexStringLower(SHA256.HashData(key.ExportSubjectPublicKeyInfo()));
}
