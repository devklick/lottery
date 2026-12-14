using System.Security.Cryptography;

namespace Lottery.Resulting.ProvablyFair.Encryption;

/// <summary>
/// Decrypts game seeds encrypted by <see cref="SeedEncryptor"/>, using the private key.
///
/// Used only by the resulting service, at draw time. Owns the key, and disposes it.
/// The seed, and its ciphertext, must never appear in logs or exception messages.
/// </summary>
public sealed class SeedDecryptor : IDisposable
{
    private readonly RSA _privateKey;

    /// <summary>
    /// Identifies the key pair (see <see cref="SeedKeys.GetKeyId"/>). Only seeds encrypted with the same key pair
    /// can be decrypted.
    /// </summary>
    public string KeyId { get; }

    /// <param name="privateKey">The private key, of at least <see cref="SeedKeys.MinimumKeySizeBits"/> bits.</param>
    public SeedDecryptor(RSA privateKey)
    {
        ArgumentNullException.ThrowIfNull(privateKey);
        SeedKeys.EnsureMinimumSize(privateKey, nameof(privateKey));
        if (!SeedKeys.HasPrivateKey(privateKey))
        {
            throw new ArgumentException("The seed decryption key must be a private key.", nameof(privateKey));
        }

        _privateKey = privateKey;
        KeyId = SeedKeys.GetKeyId(privateKey);
    }

    /// <summary>
    /// Decrypts a seed.
    /// </summary>
    /// <param name="ciphertext">The encrypted seed.</param>
    /// <param name="keyId">The <see cref="SeedEncryptor.KeyId"/> the seed was encrypted with.</param>
    /// <exception cref="CryptographicException">
    /// The seed was encrypted with a different key, or the ciphertext is invalid (e.g. corrupted or tampered with).
    /// </exception>
    public byte[] Decrypt(ReadOnlySpan<byte> ciphertext, string keyId)
    {
        // Never try the key anyway: a mismatch means the wrong key is configured, or the data is wrong.
        if (!string.Equals(keyId, KeyId, StringComparison.Ordinal))
        {
            throw new CryptographicException(
                $"The seed was encrypted with key {keyId}, but the configured key is {KeyId}.");
        }

        var seed = _privateKey.Decrypt(ciphertext, SeedKeys.Padding);
        if (seed.Length != SeedKeys.SeedLength)
        {
            CryptographicOperations.ZeroMemory(seed);
            throw new CryptographicException(
                $"The decrypted seed must be {SeedKeys.SeedLength} bytes, but is {seed.Length}.");
        }

        return seed;
    }

    public void Dispose() => _privateKey.Dispose();
}
