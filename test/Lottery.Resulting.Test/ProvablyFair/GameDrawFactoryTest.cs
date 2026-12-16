using Lottery.DB.Entities.Dbo;
using Lottery.Resulting.DependencyInjection;
using Lottery.Resulting.ProvablyFair;
using Lottery.Resulting.ProvablyFair.Encryption;
using Lottery.Resulting.ProvablyFair.Seeding;
using Lottery.Test.Common;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Lottery.Resulting.Test.ProvablyFair;

public sealed class GameDrawFactoryTest : IDisposable
{
    // Vector 1 from docs/provably-fair.md.
    private static readonly Guid GameId = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
    private const string ExpectedCommitment = "ee5864f240de352dc198f43372a23bd92efb5621397fb7a1eb566b8a7aaf52ae";

    // Quicknet round 1000000 is published at exactly this time.
    private static readonly DateTime Round1000000Time = new(2023, 9, 27, 8, 29, 24, DateTimeKind.Utc);

    private readonly SeedGeneratorStub _seedGenerator = new();
    private readonly SeedEncryptor _encryptor = new(TestSeedKeys.CreatePublicKey());
    private readonly SeedDecryptor _decryptor = new(TestSeedKeys.CreatePrivateKey());
    private readonly GameDrawFactory _factory;

    public GameDrawFactoryTest()
    {
        _factory = new GameDrawFactory(_seedGenerator, _encryptor);
    }

    public void Dispose()
    {
        _encryptor.Dispose();
        _decryptor.Dispose();
    }

    [Fact]
    public void Create_CommitsToTheSeed_MatchingSpecificationVector()
    {
        var draw = _factory.Create(GameId, Round1000000Time, null);

        Assert.Equal(ExpectedCommitment, draw.Commitment);
    }

    [Fact]
    public void Create_SetsTheDrawForTheGame_UsingCurrentAlgorithm()
    {
        var draw = _factory.Create(GameId, Round1000000Time, null);

        Assert.Equal(GameId, draw.GameId);
        Assert.Equal(DrawAlgorithms.Current, draw.AlgorithmVersion);
        Assert.Null(draw.RevealedSeed);
        Assert.Null(draw.BeaconRandomness);
        Assert.Null(draw.BeaconSignature);
    }

    [Fact]
    public void Create_WithExplicitVersion_UsesThatVersion()
    {
        var draw = _factory.Create(GameId, Round1000000Time, DrawAlgorithmVersion.V1DrandQuicknet);

        Assert.Equal(DrawAlgorithmVersion.V1DrandQuicknet, draw.AlgorithmVersion);
    }

    [Fact]
    public void Create_EncryptsTheSeed_SoTheResultingServiceCanDecryptIt()
    {
        var draw = _factory.Create(GameId, Round1000000Time, null);

        var secret = Assert.IsType<GameDrawSecret>(draw.Secret);
        Assert.Equal(GameId, secret.GameId);
        Assert.Equal(_encryptor.KeyId, secret.KeyId);
        Assert.Equal(SeedGeneratorStub.KnownSeed, _decryptor.Decrypt(secret.EncryptedSeed, secret.KeyId));
    }

    [Fact]
    public void Create_DoesNotStoreTheSeedInPlaintext()
    {
        var draw = _factory.Create(GameId, Round1000000Time, null);

        var seedHex = Convert.ToHexStringLower(SeedGeneratorStub.KnownSeed);
        Assert.DoesNotContain(seedHex, Convert.ToHexStringLower(draw.Secret!.EncryptedSeed));
        Assert.NotEqual(seedHex, draw.Commitment);
    }

    [Fact]
    public void Create_ZeroesTheSeedAfterUse()
    {
        _factory.Create(GameId, Round1000000Time, null);

        var seed = Assert.IsType<byte[]>(_seedGenerator.LastSeed);
        Assert.All(seed, b => Assert.Equal(0, b));
    }

    [Fact]
    public void Create_SeedGeneratorThrows_Propagates()
    {
        var factory = new GameDrawFactory(new ThrowingSeedGenerator(), _encryptor);

        Assert.Throws<InvalidOperationException>(() => factory.Create(GameId, Round1000000Time, null));
    }

    [Fact]
    public void Create_InvalidSeedLength_Throws_AndZeroesTheSeed()
    {
        var generator = new SeedGeneratorStub(length: 16);
        var factory = new GameDrawFactory(generator, _encryptor);

        Assert.ThrowsAny<ArgumentException>(() => factory.Create(GameId, Round1000000Time, null));
        Assert.All(generator.LastSeed!, b => Assert.Equal(0, b));
    }

    [Fact]
    public void Create_RoundIsTheFirstPublishedAtOrAfterTheDrawTime()
    {
        Assert.Equal("1000000", _factory.Create(GameId, Round1000000Time, null).BeaconRound);
        Assert.Equal("1000001", _factory.Create(GameId, Round1000000Time.AddMilliseconds(1), null).BeaconRound);
        Assert.Equal("1000000", _factory.Create(GameId, Round1000000Time.AddSeconds(-2.999), null).BeaconRound);
    }

    [Fact]
    public void Create_UnspecifiedKind_IsTreatedAsUtc()
    {
        var unspecified = DateTime.SpecifyKind(Round1000000Time, DateTimeKind.Unspecified);

        Assert.Equal("1000000", _factory.Create(GameId, unspecified, null).BeaconRound);
    }

    [Fact]
    public void Create_LocalKind_IsConvertedToUtc()
    {
        // The same instant, expressed in the machine's local time. Only meaningful when the machine isn't on UTC,
        // but must give the same round either way.
        var local = Round1000000Time.ToLocalTime();

        Assert.Equal("1000000", _factory.Create(GameId, local, null).BeaconRound);
    }

    [Fact]
    public void Create_WithRealGenerator_GivesEachDrawADifferentSeed()
    {
        var factory = new GameDrawFactory(new RandomSeedGenerator(), _encryptor);

        var first = factory.Create(GameId, Round1000000Time, null);
        var second = factory.Create(GameId, Round1000000Time, null);

        Assert.NotEqual(first.Commitment, second.Commitment);
        Assert.NotEqual(
            _decryptor.Decrypt(first.Secret!.EncryptedSeed, first.Secret.KeyId),
            _decryptor.Decrypt(second.Secret!.EncryptedSeed, second.Secret.KeyId));
    }

    [Fact]
    public void AddGameDrawFactory_ResolvesWithItsDependencies()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SeedEncryption:PublicKeyPath"] = TestSeedKeys.PublicKeyPath,
            })
            .Build();

        using var provider = new ServiceCollection()
            .AddLogging()
            .AddSeedGenerator()
            .AddSeedEncryptor(configuration)
            .AddGameDrawFactory()
            .BuildServiceProvider();

        var factory = provider.GetRequiredService<GameDrawFactory>();
        Assert.Same(factory, provider.GetRequiredService<GameDrawFactory>());
        Assert.NotNull(factory.Create(GameId, Round1000000Time, null).Secret);
    }

    [Fact]
    public void RecalculateBeaconRound_UsesTheNewDrawTime()
    {
        var draw = _factory.Create(GameId, Round1000000Time, null);

        Assert.Equal("1000020", GameDrawFactory.RecalculateBeaconRound(draw, Round1000000Time.AddMinutes(1)));
        Assert.Equal("1000001", GameDrawFactory.RecalculateBeaconRound(draw, Round1000000Time.AddMilliseconds(1)));
    }

    [Fact]
    public void RecalculateBeaconRound_MatchesCreate()
    {
        var newDrawTime = Round1000000Time.AddHours(3).AddMilliseconds(1234);
        var draw = _factory.Create(GameId, Round1000000Time, null);

        Assert.Equal(
            _factory.Create(GameId, newDrawTime, null).BeaconRound,
            GameDrawFactory.RecalculateBeaconRound(draw, newDrawTime));
    }

    [Fact]
    public void RecalculateBeaconRound_ConvertsLocalTimeToUtc()
    {
        var draw = _factory.Create(GameId, Round1000000Time, null);

        Assert.Equal("1000000", GameDrawFactory.RecalculateBeaconRound(draw, Round1000000Time.ToLocalTime()));
    }

    private sealed class SeedGeneratorStub(int length = 32) : ISeedGenerator
    {
        // Vector 1 seed from docs/provably-fair.md: 000102…1f
        public static byte[] KnownSeed => Convert.FromHexString(
            "000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f");

        // Keep the array handed out, so a test can check the factory zeroed it.
        public byte[]? LastSeed { get; private set; }

        public byte[] GenerateSeed() => LastSeed = KnownSeed[..length];
    }

    private sealed class ThrowingSeedGenerator : ISeedGenerator
    {
        public byte[] GenerateSeed() => throw new InvalidOperationException("no entropy");
    }
}
