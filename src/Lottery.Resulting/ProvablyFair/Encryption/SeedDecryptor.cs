using System.Security.Cryptography;

namespace Lottery.Resulting.ProvablyFair.Encryption;

/// <summary>
/// Decrypts game seeds encrypted by <see cref="SeedEncryptor"/>, using the private key.
///
/// Used only by the resulting service, at draw time. Holds the current private key, and any retired ones (kept
/// after the key pair is rotated), and decrypts each seed with the key it was encrypted with. Owns the keys, and
/// disposes them.
///
/// The seed, and its ciphertext, must never appear in logs or exception messages.
/// </summary>
public sealed class SeedDecryptor : IDisposable
{
    private readonly Dictionary<string, RSA> _keys = [with(StringComparer.Ordinal)];

    /// <summary>
    /// Identifies the current key pair (see <see cref="SeedKeys.GetKeyId"/>): the one the API should be encrypting
    /// new seeds with.
    /// </summary>
    public string KeyId { get; }

    /// <summary>
    /// Identifies the retired key pairs. Seeds encrypted with these can still be decrypted.
    /// </summary>
    public IReadOnlyList<string> RetiredKeyIds { get; }

    /// <param name="privateKey">The current private key, of at least <see cref="SeedKeys.MinimumKeySizeBits"/> bits.</param>
    /// <param name="retiredPrivateKeys">Previous private keys, with the same requirements. Optional.</param>
    public SeedDecryptor(RSA privateKey, IEnumerable<RSA>? retiredPrivateKeys = null)
    {
        KeyId = Add(privateKey, nameof(privateKey));
        RetiredKeyIds = [.. (retiredPrivateKeys ?? []).Select(key => Add(key, nameof(retiredPrivateKeys)))];
    }

    private string Add(RSA key, string paramName)
    {
        ArgumentNullException.ThrowIfNull(key, paramName);
        SeedKeys.EnsureMinimumSize(key, paramName);
        if (!SeedKeys.HasPrivateKey(key))
        {
            throw new ArgumentException("The seed decryption key must be a private key.", paramName);
        }

        var keyId = SeedKeys.GetKeyId(key);

        return _keys.TryAdd(keyId, key)
            ? keyId
            : throw new ArgumentException($"The seed decryption key {keyId} was given more than once.", paramName);
    }

    /// <summary>
    /// Decrypts a seed, with the key it was encrypted with.
    /// </summary>
    /// <param name="ciphertext">The encrypted seed.</param>
    /// <param name="keyId">The <see cref="SeedEncryptor.KeyId"/> the seed was encrypted with.</param>
    /// <exception cref="CryptographicException">
    /// The key the seed was encrypted with isn't held, or the ciphertext is invalid (e.g. corrupted or tampered with).
    /// </exception>
    public byte[] Decrypt(ReadOnlySpan<byte> ciphertext, string keyId)
    {
        // Never try another key: a mismatch means the key isn't configured, or the data is wrong.
        if (!_keys.TryGetValue(keyId, out var key))
        {
            throw new CryptographicException(
                $"The seed was encrypted with key {keyId}, which isn't configured. " +
                $"The configured keys are {string.Join(", ", _keys.Keys)}.");
        }

        var seed = key.Decrypt(ciphertext, SeedKeys.Padding);
        if (seed.Length != SeedKeys.SeedLength)
        {
            CryptographicOperations.ZeroMemory(seed);
            throw new CryptographicException(
                $"The decrypted seed must be {SeedKeys.SeedLength} bytes, but is {seed.Length}.");
        }

        return seed;
    }

    public void Dispose()
    {
        foreach (var key in _keys.Values)
        {
            key.Dispose();
        }
    }
}
