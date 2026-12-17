using System.Security.Cryptography;

using Lottery.Resulting.DependencyInjection;
using Lottery.Resulting.ProvablyFair.Encryption;
using Lottery.Test.Common;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lottery.Resulting.Test.ProvablyFair.Encryption;

/// <summary>
/// Tests <see cref="ServiceCollectionExtensions.AddSeedEncryptor"/> and
/// <see cref="ServiceCollectionExtensions.AddSeedDecryptor"/> in a real host: the key must be loaded and checked when
/// the host starts, so that a bad configuration stops the app starting rather than failing at first use.
/// </summary>
public class SeedEncryptionRegistrationTest
{
    private static IHost BuildHost(
        Action<IServiceCollection, IConfiguration> register,
        string? publicKeyPath = null,
        string? privateKeyPath = null,
        string[]? retiredPrivateKeyPaths = null)
    {
        var builder = Host.CreateApplicationBuilder();
        var config = new Dictionary<string, string?>
        {
            ["SeedEncryption:PublicKeyPath"] = publicKeyPath,
            ["SeedEncryption:PrivateKeyPath"] = privateKeyPath,
        };
        for (var i = 0; i < (retiredPrivateKeyPaths?.Length ?? 0); i++)
        {
            config[$"SeedEncryption:RetiredPrivateKeyPaths:{i}"] = retiredPrivateKeyPaths![i];
        }
        builder.Configuration.AddInMemoryCollection(config);
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(new CapturingLoggerProvider());
        register(builder.Services, builder.Configuration);
        return builder.Build();
    }

    private static void AddEncryptor(IServiceCollection services, IConfiguration config) => services.AddSeedEncryptor(config);
    private static void AddDecryptor(IServiceCollection services, IConfiguration config) => services.AddSeedDecryptor(config);

    [Fact]
    public async Task Encryptor_LoadsThePublicKey_AndLogsItsKeyId()
    {
        using var host = BuildHost(AddEncryptor, publicKeyPath: TestSeedKeys.PublicKeyPath);

        await host.StartAsync(TestContext.Current.CancellationToken);

        var encryptor = host.Services.GetRequiredService<SeedEncryptor>();
        using var expected = new SeedEncryptor(TestSeedKeys.CreatePublicKey());
        Assert.Equal(expected.KeyId, encryptor.KeyId);
        Assert.Contains(CapturingLoggerProvider.Messages(host), m => m.Contains(encryptor.KeyId));
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Decryptor_LoadsThePrivateKey_AndLogsItsKeyId()
    {
        using var host = BuildHost(AddDecryptor, privateKeyPath: TestSeedKeys.PrivateKeyPath);

        await host.StartAsync(TestContext.Current.CancellationToken);

        var decryptor = host.Services.GetRequiredService<SeedDecryptor>();
        using var expected = new SeedDecryptor(TestSeedKeys.CreatePrivateKey());
        Assert.Equal(expected.KeyId, decryptor.KeyId);
        Assert.Contains(CapturingLoggerProvider.Messages(host), m => m.Contains(decryptor.KeyId));
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Decryptor_LoadsRetiredKeys_AndLogsTheirKeyIds()
    {
        using var oldKey = RSA.Create(3072);
        var oldKeyPath = TestSeedKeys.WriteKeyFile(oldKey.ExportPkcs8PrivateKeyPem());
        using var oldEncryptor = new SeedEncryptor(RSA.Create(oldKey.ExportParameters(false)));
        using var host = BuildHost(AddDecryptor, privateKeyPath: TestSeedKeys.PrivateKeyPath, retiredPrivateKeyPaths: [oldKeyPath]);

        await host.StartAsync(TestContext.Current.CancellationToken);

        var decryptor = host.Services.GetRequiredService<SeedDecryptor>();
        Assert.Equal([oldEncryptor.KeyId], decryptor.RetiredKeyIds);
        Assert.Contains(CapturingLoggerProvider.Messages(host), m => m.Contains("retired") && m.Contains(oldEncryptor.KeyId));
        var seed = RandomNumberGenerator.GetBytes(32);
        var (ciphertext, keyId) = oldEncryptor.Encrypt(seed);
        Assert.Equal(seed, decryptor.Decrypt(ciphertext, keyId));
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Decryptor_RetiredKeyFileDoesNotExist_FailsAtStartup()
    {
        using var host = BuildHost(AddDecryptor,
            privateKeyPath: TestSeedKeys.PrivateKeyPath,
            retiredPrivateKeyPaths: [Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.pem")]);

        await Assert.ThrowsAsync<FileNotFoundException>(() => host.StartAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Encryptor_NoPath_FailsAtStartup()
    {
        using var host = BuildHost(AddEncryptor);

        await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Decryptor_NoPath_FailsAtStartup()
    {
        using var host = BuildHost(AddDecryptor);

        await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Encryptor_FileDoesNotExist_FailsAtStartup()
    {
        using var host = BuildHost(AddEncryptor, publicKeyPath: Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.pem"));

        await Assert.ThrowsAsync<FileNotFoundException>(() => host.StartAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Encryptor_FileIsNotAKey_FailsAtStartup()
    {
        using var host = BuildHost(AddEncryptor, publicKeyPath: TestSeedKeys.WriteKeyFile("not a key"));

        await Assert.ThrowsAsync<ArgumentException>(() => host.StartAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Encryptor_GivenThePrivateKey_FailsAtStartup()
    {
        // The API must never be able to decrypt seeds, even if misconfigured with the private key
        using var host = BuildHost(AddEncryptor, publicKeyPath: TestSeedKeys.PrivateKeyPath);

        var exception = await Assert.ThrowsAsync<ArgumentException>(() => host.StartAsync(TestContext.Current.CancellationToken));
        Assert.Equal("publicKey", exception.ParamName);
    }

    [Fact]
    public async Task Decryptor_GivenThePublicKey_FailsAtStartup()
    {
        using var host = BuildHost(AddDecryptor, privateKeyPath: TestSeedKeys.PublicKeyPath);

        var exception = await Assert.ThrowsAsync<ArgumentException>(() => host.StartAsync(TestContext.Current.CancellationToken));
        Assert.Equal("privateKey", exception.ParamName);
    }

    [Fact]
    public async Task Encryptor_SmallKey_FailsAtStartup()
    {
        using var key = RSA.Create(2048);
        using var host = BuildHost(AddEncryptor, publicKeyPath: TestSeedKeys.WriteKeyFile(key.ExportSubjectPublicKeyInfoPem()));

        var exception = await Assert.ThrowsAsync<ArgumentException>(() => host.StartAsync(TestContext.Current.CancellationToken));
        Assert.Equal("publicKey", exception.ParamName);
    }

    /// <summary>
    /// Captures log messages, so tests can check what was logged.
    /// </summary>
    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly List<string> _messages = [];

        public static IReadOnlyList<string> Messages(IHost host)
        {
            var provider = host.Services.GetServices<ILoggerProvider>().OfType<CapturingLoggerProvider>().Single();
            lock (provider._messages) return [.. provider._messages];
        }

        public ILogger CreateLogger(string categoryName) => new Logger(_messages);

        public void Dispose() { }

        private sealed class Logger(List<string> messages) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                lock (messages) messages.Add(formatter(state, exception));
            }
        }
    }
}
