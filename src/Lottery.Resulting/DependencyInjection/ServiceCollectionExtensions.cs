using System.Security.Cryptography;

using Lottery.Resulting.Options;
using Lottery.Resulting.ProvablyFair;
using Lottery.Resulting.ProvablyFair.Beacon;
using Lottery.Resulting.ProvablyFair.Encryption;
using Lottery.Resulting.ProvablyFair.Seeding;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Lottery.Resulting.DependencyInjection;

public static partial class ServiceCollectionExtensions
{
    /// <summary>
    /// How long a single request to a beacon endpoint may take before it's treated as a failure, and the next
    /// endpoint tried.
    /// </summary>
    private static readonly TimeSpan BeaconRequestTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Adds a client for each kind of <see cref="RandomnessBeacon"/>: currently <see cref="IBeaconClient{TBeacon}"/>
    /// of <see cref="DrandBeacon"/>, as a typed <see cref="HttpClient"/>. Also adds <see cref="TimeProvider.System"/>
    /// if no <see cref="TimeProvider"/> is registered.
    /// </summary>
    public static IServiceCollection AddBeaconClients(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddHttpClient<IBeaconClient<DrandBeacon>, DrandBeaconClient>(
            client => client.Timeout = BeaconRequestTimeout);

        return services;
    }

    /// <summary>
    /// Adds the <see cref="ISeedGenerator"/> that creates each game's secret seed.
    /// </summary>
    public static IServiceCollection AddSeedGenerator(this IServiceCollection services)
        => services.AddSingleton<ISeedGenerator, RandomSeedGenerator>();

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
            new SeedEncryptor(LoadKey(sp.GetRequiredService<IOptions<SeedEncryptorOptions>>().Value.PublicKeyPath)));

        // Registered as a hosted service so that the encryptor is created when the app starts. The host resolves
        // every hosted service on startup, which runs this factory, which resolves the SeedEncryptor singleton:
        // that loads and checks the key, and throws if it's missing or invalid, stopping the app starting.
        // Otherwise nothing would ask for the encryptor until the first game is created, and a bad key would only
        // be found then. The check itself only logs the key id.
        services.AddHostedService(sp => new SeedKeyStartupCheck(
            [("encryption (public)", sp.GetRequiredService<SeedEncryptor>().KeyId)],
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
        {
            var options = sp.GetRequiredService<IOptions<SeedDecryptorOptions>>().Value;
            var keys = new List<RSA>();
            try
            {
                foreach (var path in options.RetiredPrivateKeyPaths.Prepend(options.PrivateKeyPath))
                {
                    keys.Add(LoadKey(path));
                }
                return new SeedDecryptor(keys[0], keys.Skip(1));
            }
            catch
            {
                keys.ForEach(key => key.Dispose());
                throw;
            }
        });

        // Registered as a hosted service so that the decryptor is created when the app starts. The host resolves
        // every hosted service on startup, which runs this factory, which resolves the SeedDecryptor singleton:
        // that loads and checks the keys, and throws if any is missing or invalid, stopping the app starting.
        // Otherwise nothing would ask for the decryptor until the first draw, possibly days later, and a bad key
        // would only be found then. The check itself only logs the key ids.
        services.AddHostedService(sp =>
        {
            var decryptor = sp.GetRequiredService<SeedDecryptor>();
            return new SeedKeyStartupCheck(
                [
                    ("decryption (private)", decryptor.KeyId),
                    .. decryptor.RetiredKeyIds.Select(keyId => ("retired decryption (private)", keyId)),
                ],
                sp.GetRequiredService<ILogger<SeedKeyStartupCheck>>());
        });

        return services;
    }

    /// <summary>
    /// Adds the <see cref="ProvablyFairDrawer"/>, which needs the beacon clients and the <see cref="SeedDecryptor"/>
    /// (see <see cref="AddBeaconClients"/> and <see cref="AddSeedDecryptor"/>), so only the resulting service can use it.
    /// Scoped, as the beacon client is a typed <see cref="HttpClient"/>, which shouldn't be held by a singleton.
    /// </summary>
    public static IServiceCollection AddProvablyFairDrawer(this IServiceCollection services)
        => services.AddScoped<ProvablyFairDrawer>();

    /// <summary>
    /// Adds the <see cref="AutomatedResultService"/> used by the result worker, and the <see cref="ProvablyFairDrawer"/>
    /// it uses. Also needs <see cref="ResultService"/> and its repository, the seed decryptor
    /// (<see cref="AddSeedDecryptor"/>) and the beacon clients (<see cref="AddBeaconClients"/>).
    /// </summary>
    public static IServiceCollection AddAutomatedResultService(this IServiceCollection services)
        => services.AddProvablyFairDrawer().AddScoped<AutomatedResultService>();

    public static IServiceCollection AddGameDrawFactory(this IServiceCollection services) => services.AddSingleton<GameDrawFactory>();

    /// <summary>
    /// Reads a PEM key from a file.
    /// </summary>
    private static RSA LoadKey(string path)
    {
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
    /// Logs the key ids at startup, so they can be compared between the API and the resulting service.
    ///
    /// Its registration is what makes a bad key stop the app starting: the factory that creates it resolves the
    /// encryptor or decryptor, which loads and checks the keys (see <see cref="AddSeedEncryptor"/> and
    /// <see cref="AddSeedDecryptor"/>). This class itself only logs.
    /// </summary>
    private sealed partial class SeedKeyStartupCheck(
        IReadOnlyList<(string KeyType, string KeyId)> keys,
        ILogger<SeedKeyStartupCheck> logger)
        : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            foreach (var (keyType, keyId) in keys)
            {
                LogKeyLoaded(keyType, keyId);
            }
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        [LoggerMessage(Level = LogLevel.Information, Message = "Seed {keyType} key loaded, with key id {keyId}")]
        private partial void LogKeyLoaded(string keyType, string keyId);
    }
}
