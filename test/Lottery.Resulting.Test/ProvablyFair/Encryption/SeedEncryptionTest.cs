using System.Security.Cryptography;

using Lottery.Resulting.ProvablyFair.Encryption;
using Lottery.Test.Common;

namespace Lottery.Resulting.Test.ProvablyFair.Encryption;

public class SeedEncryptionTest
{
    /// <summary>
    /// A public key, and its fingerprint as calculated by
    /// <c>openssl pkey -pubin -in public.pem -outform DER | sha256sum</c>.
    /// </summary>
    private const string OpenSslPublicKey = """
        -----BEGIN PUBLIC KEY-----
        MIIBojANBgkqhkiG9w0BAQEFAAOCAY8AMIIBigKCAYEAsP/k91aa1tlDdUFffaly
        KvEkiJuDajKuytJqT5iuICLr68hYL2tW53/Zz4rvH5aP9ZtSGONeOhNccEgH4FjQ
        PboDxnc2VSsnknYzQmWEKy2Gr8L+BFiVa4xE8pzkJh2NFsAwT6a04vWMTa4US//S
        d4DxIHB+lFy5G7n+cxmsZyVqeyNUqP7cbU5sPQgVD+vfzgL5dTEXE4+hPQSiO7ID
        md/aWsq2RPdP4h+lbEFlOuZP61g308/jUvCVfipdzc/2g+WAHO70c80AJ/tliAZ+
        EJTm5Oc62TeNTckk+UInl0ayQEb1M4Rq+ZWc+iBgfnVGCgQlMRsRUbDv9CGGZveJ
        zDb4lLP+4GZfGxFrkYgD64Ca18JuKMjz9mmOOvYp4VkdyDcd63dH2Rca37DM0jik
        ajGKw+E7PulqY/S9z5B1y92g2+DIxMTc+GVBjjiQFpVjxBSrPMu8ug7pyXMBqdzT
        ZZhBrFtBfRiVBQ91s0gdrXPhjyjCb9LzOYz6lsfqcAdFAgMBAAE=
        -----END PUBLIC KEY-----
        """;

    private const string OpenSslFingerprint = "5232c0862e7278659b184f994b270bcc6bc8d8ad37f363ac39daf09998690543";

    private static byte[] NewSeed() => RandomNumberGenerator.GetBytes(32);

    private static RSA PublicKeyOf(RSA key)
    {
        var publicKey = RSA.Create();
        publicKey.ImportSubjectPublicKeyInfo(key.ExportSubjectPublicKeyInfo(), out _);
        return publicKey;
    }

    #region Encrypt and decrypt

    [Fact]
    public void EncryptThenDecrypt_ReturnsTheSeed()
    {
        using var encryptor = new SeedEncryptor(TestSeedKeys.CreatePublicKey());
        using var decryptor = new SeedDecryptor(TestSeedKeys.CreatePrivateKey());
        var seed = NewSeed();

        var (ciphertext, keyId) = encryptor.Encrypt(seed);

        Assert.Equal(seed, decryptor.Decrypt(ciphertext, keyId));
    }

    [Fact]
    public void Encrypt_SameSeedTwice_GivesDifferentCiphertexts()
    {
        using var encryptor = new SeedEncryptor(TestSeedKeys.CreatePublicKey());
        using var decryptor = new SeedDecryptor(TestSeedKeys.CreatePrivateKey());
        var seed = NewSeed();

        var (first, keyId) = encryptor.Encrypt(seed);
        var (second, _) = encryptor.Encrypt(seed);

        Assert.NotEqual(first, second);
        Assert.Equal(seed, decryptor.Decrypt(first, keyId));
        Assert.Equal(seed, decryptor.Decrypt(second, keyId));
    }

    [Fact]
    public void Encrypt_ReturnsTheEncryptorsKeyId()
    {
        using var encryptor = new SeedEncryptor(TestSeedKeys.CreatePublicKey());

        var (_, keyId) = encryptor.Encrypt(NewSeed());

        Assert.Equal(encryptor.KeyId, keyId);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    [InlineData(33)]
    public void Encrypt_SeedNot32Bytes_Throws(int length)
    {
        using var encryptor = new SeedEncryptor(TestSeedKeys.CreatePublicKey());

        Assert.Throws<ArgumentException>("seed", () => encryptor.Encrypt(new byte[length]));
    }

    [Fact]
    public void Decrypt_DifferentKeyId_Throws()
    {
        using var encryptor = new SeedEncryptor(TestSeedKeys.CreatePublicKey());
        using var decryptor = new SeedDecryptor(TestSeedKeys.CreatePrivateKey());
        var (ciphertext, _) = encryptor.Encrypt(NewSeed());

        Assert.Throws<CryptographicException>(() => decryptor.Decrypt(ciphertext, new string('0', 64)));
    }

    [Fact]
    public void Decrypt_TamperedCiphertext_Throws()
    {
        using var encryptor = new SeedEncryptor(TestSeedKeys.CreatePublicKey());
        using var decryptor = new SeedDecryptor(TestSeedKeys.CreatePrivateKey());
        var (ciphertext, keyId) = encryptor.Encrypt(NewSeed());

        ciphertext[ciphertext.Length / 2] ^= 1;

        Assert.ThrowsAny<CryptographicException>(() => decryptor.Decrypt(ciphertext, keyId));
    }

    [Fact]
    public void Decrypt_WithADifferentPrivateKey_Throws()
    {
        using var otherKey = RSA.Create(3072);
        using var encryptor = new SeedEncryptor(PublicKeyOf(otherKey));
        using var decryptor = new SeedDecryptor(TestSeedKeys.CreatePrivateKey());
        var (ciphertext, _) = encryptor.Encrypt(NewSeed());

        // Even when told the ciphertext is for its key, the wrong key can't decrypt it
        Assert.ThrowsAny<CryptographicException>(() => decryptor.Decrypt(ciphertext, decryptor.KeyId));
    }

    [Fact]
    public void Decrypt_Failures_NeverIncludeTheSeedOrCiphertext()
    {
        using var encryptor = new SeedEncryptor(TestSeedKeys.CreatePublicKey());
        using var decryptor = new SeedDecryptor(TestSeedKeys.CreatePrivateKey());
        var seed = NewSeed();
        var (ciphertext, keyId) = encryptor.Encrypt(seed);
        var tampered = ciphertext.ToArray();
        tampered[0] ^= 1;

        var failures = new[]
        {
            Record.Exception(() => decryptor.Decrypt(ciphertext, new string('0', 64))),
            Record.Exception(() => decryptor.Decrypt(tampered, keyId)),
        };

        var secrets = new[]
        {
            Convert.ToHexStringLower(seed), Convert.ToHexString(seed), Convert.ToBase64String(seed),
            Convert.ToHexStringLower(ciphertext), Convert.ToHexString(ciphertext), Convert.ToBase64String(ciphertext),
        };
        foreach (var failure in failures)
        {
            Assert.NotNull(failure);
            foreach (var secret in secrets)
            {
                Assert.DoesNotContain(secret, failure.ToString(), StringComparison.Ordinal);
            }
        }
    }

    #endregion

    #region Key rotation

    [Fact]
    public void Decrypt_SeedEncryptedWithARetiredKey_UsesThatKey()
    {
        using var oldKey = RSA.Create(3072);
        using var oldEncryptor = new SeedEncryptor(PublicKeyOf(oldKey));
        using var newEncryptor = new SeedEncryptor(TestSeedKeys.CreatePublicKey());
        using var decryptor = new SeedDecryptor(TestSeedKeys.CreatePrivateKey(), [RSA.Create(oldKey.ExportParameters(true))]);
        var oldSeed = NewSeed();
        var newSeed = NewSeed();

        var (oldCiphertext, oldKeyId) = oldEncryptor.Encrypt(oldSeed);
        var (newCiphertext, newKeyId) = newEncryptor.Encrypt(newSeed);

        Assert.Equal(oldSeed, decryptor.Decrypt(oldCiphertext, oldKeyId));
        Assert.Equal(newSeed, decryptor.Decrypt(newCiphertext, newKeyId));
        Assert.Equal(newEncryptor.KeyId, decryptor.KeyId);
        Assert.Equal([oldEncryptor.KeyId], decryptor.RetiredKeyIds);
    }

    [Fact]
    public void Decryptor_RetiredKeyIsPublic_Throws()
    {
        using var oldKey = RSA.Create(3072);

        Assert.Throws<ArgumentException>("retiredPrivateKeys",
            () => new SeedDecryptor(TestSeedKeys.CreatePrivateKey(), [PublicKeyOf(oldKey)]));
    }

    [Fact]
    public void Decryptor_RetiredKeySmallerThan3072Bits_Throws()
    {
        Assert.Throws<ArgumentException>("retiredPrivateKeys",
            () => new SeedDecryptor(TestSeedKeys.CreatePrivateKey(), [RSA.Create(2048)]));
    }

    [Fact]
    public void Decryptor_SameKeyGivenTwice_Throws()
    {
        Assert.Throws<ArgumentException>("retiredPrivateKeys",
            () => new SeedDecryptor(TestSeedKeys.CreatePrivateKey(), [TestSeedKeys.CreatePrivateKey()]));
    }

    #endregion

    #region Keys

    [Fact]
    public void KeyId_MatchesOpenSslFingerprint()
    {
        using var key = RSA.Create();
        key.ImportFromPem(OpenSslPublicKey);

        using var encryptor = new SeedEncryptor(key);

        Assert.Equal(OpenSslFingerprint, encryptor.KeyId);
    }

    [Fact]
    public void KeyId_IsTheSameForBothHalvesOfAKeyPair()
    {
        using var encryptor = new SeedEncryptor(TestSeedKeys.CreatePublicKey());
        using var decryptor = new SeedDecryptor(TestSeedKeys.CreatePrivateKey());

        Assert.Equal(encryptor.KeyId, decryptor.KeyId);
    }

    [Fact]
    public void Encryptor_PrivateKey_Throws()
    {
        using var key = TestSeedKeys.CreatePrivateKey();

        Assert.Throws<ArgumentException>("publicKey", () => new SeedEncryptor(key));
    }

    [Fact]
    public void Decryptor_PublicKey_Throws()
    {
        using var key = TestSeedKeys.CreatePublicKey();

        Assert.Throws<ArgumentException>("privateKey", () => new SeedDecryptor(key));
    }

    [Fact]
    public void Encryptor_KeySmallerThan3072Bits_Throws()
    {
        using var key = RSA.Create(2048);
        using var publicKey = PublicKeyOf(key);

        Assert.Throws<ArgumentException>("publicKey", () => new SeedEncryptor(publicKey));
    }

    [Fact]
    public void Decryptor_KeySmallerThan3072Bits_Throws()
    {
        using var key = RSA.Create(2048);

        Assert.Throws<ArgumentException>("privateKey", () => new SeedDecryptor(key));
    }

    [Fact]
    public void Keys_LargerThan3072Bits_AreAccepted()
    {
        using var key = RSA.Create(4096);
        using var encryptor = new SeedEncryptor(PublicKeyOf(key));
        using var decryptor = new SeedDecryptor(key);
        var seed = NewSeed();

        var (ciphertext, keyId) = encryptor.Encrypt(seed);

        Assert.Equal(seed, decryptor.Decrypt(ciphertext, keyId));
    }

    #endregion
}
