using System.Security.Cryptography;

using Lottery.Resulting.Options;
using Lottery.Resulting.ProvablyFair.Encryption;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lottery.Resulting.DependencyInjection;

public static partial class ServiceCollectionExtensions
{
    /// <summary>
    /// Adds the <see cref="SeedEncryptor"/>, loading the public key from <see cref="SeedEncryptorOptions.PublicKeyPath"/>
    /// (bound from the <see cref="SeedEncryptorOptions.Name"/> configuration section).
    /// The options are validated, the key loaded and its id logged when the app starts, so a missing or invalid key
    /// stops it starting.
    /// </summary>
    public static IServiceCollection AddSeedEncryptor(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<SeedEncryptorOptions>()
            .Bind(configuration.GetSection(SeedEncryptorOptions.Name))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton(sp =>
            new SeedEncryptor(sp.LoadKey<SeedEncryptorOptions>(options => options.PublicKeyPath)));

        services.AddHostedService(sp => new SeedKeyStartupCheck(
            "encryption (public)",
            sp.GetRequiredService<SeedEncryptor>().KeyId,
            sp.GetRequiredService<ILogger<SeedKeyStartupCheck>>()));

        return services;
    }

    /// <summary>
    /// Adds the <see cref="SeedDecryptor"/>, loading the private key from <see cref="SeedDecryptorOptions.PrivateKeyPath"/>
    /// (bound from the <see cref="SeedDecryptorOptions.Name"/> configuration section).
    /// The options are validated, the key loaded and its id logged when the app starts, so a missing or invalid key
    /// stops it starting.
    /// </summary>
    public static IServiceCollection AddSeedDecryptor(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<SeedDecryptorOptions>()
            .Bind(configuration.GetSection(SeedDecryptorOptions.Name))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton(sp =>
            new SeedDecryptor(sp.LoadKey<SeedDecryptorOptions>(options => options.PrivateKeyPath)));

        services.AddHostedService(sp => new SeedKeyStartupCheck(
            "decryption (private)",
            sp.GetRequiredService<SeedDecryptor>().KeyId,
            sp.GetRequiredService<ILogger<SeedKeyStartupCheck>>()));

        return services;
    }

    /// <summary>
    /// Reads a PEM key from the path given by the options.
    /// </summary>
    private static RSA LoadKey<TOptions>(this IServiceProvider sp, Func<TOptions, string> getPath) where TOptions : class
    {
        var path = getPath(sp.GetRequiredService<IOptions<TOptions>>().Value);
        var rsa = RSA.Create();
        try
        {
            rsa.ImportFromPem(File.ReadAllText(path));
            return rsa;
        }
        catch
        {
            rsa.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Creating this at startup creates the encryptor or decryptor, which loads and checks the key.
    /// Logs the key id, so it can be compared between the API and the resulting service.
    /// </summary>
    private sealed partial class SeedKeyStartupCheck(string keyType, string keyId, ILogger<SeedKeyStartupCheck> logger)
        : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            LogKeyLoaded(keyType, keyId);
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        [LoggerMessage(Level = LogLevel.Information, Message = "Seed {keyType} key loaded, with key id {keyId}")]
        private partial void LogKeyLoaded(string keyType, string keyId);
    }
}
