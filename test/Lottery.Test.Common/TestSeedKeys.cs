using System.Security.Cryptography;

namespace Lottery.Test.Common;

/// <summary>
/// A seed encryption key pair for tests, generated once per test run and written to PEM files in a temporary
/// directory, so that tests can configure the real key loading (<c>SeedEncryption:PublicKeyPath</c> /
/// <c>SeedEncryption:PrivateKeyPath</c>). Never use these keys outside tests.
/// </summary>
public static class TestSeedKeys
{
    private static readonly Lazy<KeyFiles> Files = new(Create);

    /// <summary>
    /// The path to the public key PEM file.
    /// </summary>
    public static string PublicKeyPath => Files.Value.PublicKeyPath;

    /// <summary>
    /// The path to the private key PEM file.
    /// </summary>
    public static string PrivateKeyPath => Files.Value.PrivateKeyPath;

    /// <summary>
    /// Creates a new <see cref="RSA"/> instance holding only the public key. The caller owns it.
    /// </summary>
    public static RSA CreatePublicKey() => Load(PublicKeyPath);

    /// <summary>
    /// Creates a new <see cref="RSA"/> instance holding the private key. The caller owns it.
    /// </summary>
    public static RSA CreatePrivateKey() => Load(PrivateKeyPath);

    /// <summary>
    /// Writes a PEM to a new file in the test key directory, and returns its path.
    /// For tests that need a key file with other contents (e.g. a key that should be rejected).
    /// </summary>
    public static string WriteKeyFile(string pem)
    {
        var path = Path.Combine(Files.Value.Directory, $"{Guid.NewGuid():N}.pem");
        File.WriteAllText(path, pem);
        return path;
    }

    private static RSA Load(string path)
    {
        var rsa = RSA.Create();
        rsa.ImportFromPem(File.ReadAllText(path));
        return rsa;
    }

    private static KeyFiles Create()
    {
        var directory = Directory.CreateTempSubdirectory("lottery-test-keys-").FullName;
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { Directory.Delete(directory, recursive: true); } catch { /* best effort */ }
        };

        using var rsa = RSA.Create(3072);
        var publicKeyPath = Path.Combine(directory, "seed-public.pem");
        var privateKeyPath = Path.Combine(directory, "seed-private.pem");
        File.WriteAllText(publicKeyPath, rsa.ExportSubjectPublicKeyInfoPem());
        File.WriteAllText(privateKeyPath, rsa.ExportPkcs8PrivateKeyPem());
        return new(directory, publicKeyPath, privateKeyPath);
    }

    private sealed record KeyFiles(string Directory, string PublicKeyPath, string PrivateKeyPath);
}
