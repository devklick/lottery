using System.Security.Cryptography;

namespace Lottery.Resulting.ProvablyFair.Encryption;

/// <summary>
/// Encrypts game seeds with the public key, so that they can be stored without revealing them.
/// Only <see cref="SeedDecryptor"/>, which holds the private key, can decrypt them.
///
/// Used by the API, when a game is created. Accepts only a public key, so the API can never decrypt a seed.
/// Owns the key, and disposes it.
/// </summary>
public sealed class SeedEncryptor : IDisposable
{
    private readonly RSA _publicKey;

    /// <summary>
    /// Identifies the key pair (see <see cref="SeedKeys.GetKeyId"/>). Stored with each encrypted seed, so the
    /// resulting service knows which private key to decrypt it with.
    /// </summary>
    public string KeyId { get; }

    /// <param name="publicKey">
    /// The public key, of at least <see cref="SeedKeys.MinimumKeySizeBits"/> bits. A private key is rejected.
    /// </param>
    public SeedEncryptor(RSA publicKey)
    {
        ArgumentNullException.ThrowIfNull(publicKey);
        SeedKeys.EnsureMinimumSize(publicKey, nameof(publicKey));
        if (SeedKeys.HasPrivateKey(publicKey))
        {
            throw new ArgumentException(
                "The seed encryption key must be a public key only: whoever encrypts seeds must not be able to decrypt them.",
                nameof(publicKey));
        }

        _publicKey = publicKey;
        KeyId = SeedKeys.GetKeyId(publicKey);
    }

    /// <summary>
    /// Encrypts the seed. Encryption is randomised, so encrypting the same seed twice gives different ciphertexts.
    /// </summary>
    /// <returns>The ciphertext, and the <see cref="KeyId"/> of the key it was encrypted with.</returns>
    public (byte[] Ciphertext, string KeyId) Encrypt(ReadOnlySpan<byte> seed)
    {
        if (seed.Length != SeedKeys.SeedLength)
        {
            throw new ArgumentException($"A seed must be {SeedKeys.SeedLength} bytes, but is {seed.Length}.", nameof(seed));
        }

        return (_publicKey.Encrypt(seed, SeedKeys.Padding), KeyId);
    }

    public void Dispose() => _publicKey.Dispose();
}
