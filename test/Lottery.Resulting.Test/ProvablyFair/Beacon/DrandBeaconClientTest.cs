using System.Net;
using System.Security.Cryptography;
using System.Text;

using Lottery.DB.Entities.Dbo;
using Lottery.Resulting.DependencyInjection;
using Lottery.Resulting.ProvablyFair;
using Lottery.Resulting.ProvablyFair.Beacon;

using Microsoft.Extensions.DependencyInjection;

namespace Lottery.Resulting.Test.ProvablyFair.Beacon;

public class DrandBeaconClientTest
{
    // Real data: quicknet round 1000000, as served by every endpoint (and used in the specification).
    private const string Round = "1000000";
    private const string Randomness = "b22aad4794f7451896f7a371aa46106fd84d919f3f569acd5b2fddf1d1440af3";
    private const string Signature = "83ad29e4c409f9470fc2ef02f90214df49e02b441a1a241a82d622d9f608ef98fd8b11a029f1bee9d9e83b45088abe72";
    private const string ValidBody = $$"""{"round":{{Round}},"randomness":"{{Randomness}}","signature":"{{Signature}}"}""";

    private static readonly DrandBeacon Quicknet =
        (DrandBeacon)DrawAlgorithms.Get(DrawAlgorithmVersion.V1DrandQuicknet).Beacon;

    private static readonly DateTimeOffset RoundTime = Quicknet.GetRoundTime(Round);

    // Well after the round was published, outside the grace period.
    private static readonly DateTimeOffset Later = RoundTime.AddDays(1);

    private static readonly string[] Hosts = [.. Quicknet.Endpoints.Select(e => e.Host)];

    [Fact]
    public void TestData_IsTheRealRound()
    {
        // The randomness really is the hash of the signature, so the tests below exercise real verification.
        Assert.Equal(Randomness, Convert.ToHexStringLower(SHA256.HashData(Convert.FromHexString(Signature))));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1695803364), RoundTime);
    }

    [Fact]
    public async Task GetRound_AllEndpointsAvailable_ReturnsVerifiedRoundFromTwoEndpoints()
    {
        var handler = new StubHandler(_ => Ok(ValidBody));

        var result = await CreateClient(handler, Later).GetRoundAsync(Quicknet, Round, TestContext.Current.CancellationToken);

        var round = Assert.IsType<BeaconResult.Available>(result).Round;
        Assert.Equal(Round, round.Round);
        Assert.Equal(Randomness, Convert.ToHexStringLower(round.Randomness));
        Assert.Equal(Signature, Convert.ToHexStringLower(round.Signature));

        // Stops once two endpoints agree.
        Assert.Equal(Hosts[..2], handler.RequestedHosts);
    }

    [Fact]
    public async Task GetRound_RequestsV1Path()
    {
        var handler = new StubHandler(_ => Ok(ValidBody));

        await CreateClient(handler, Later).GetRoundAsync(Quicknet, Round, TestContext.Current.CancellationToken);

        Assert.Equal(
            $"https://api.drand.sh/{Quicknet.ChainHash}/public/{Round}",
            handler.Requests[0].AbsoluteUri);
    }

    [Fact]
    public async Task GetRound_WithoutRandomnessInResponse_ComputesIt()
    {
        var handler = new StubHandler(_ => Ok($$"""{"round":{{Round}},"signature":"{{Signature}}"}"""));

        var result = await CreateClient(handler, Later).GetRoundAsync(Quicknet, Round, TestContext.Current.CancellationToken);

        var round = Assert.IsType<BeaconResult.Available>(result).Round;
        Assert.Equal(Randomness, Convert.ToHexStringLower(round.Randomness));
    }

    [Fact]
    public async Task GetRound_FailingEndpoints_FallsBackToNextEndpoints()
    {
        var handler = new StubHandler(request => request.RequestUri!.Host switch
        {
            "api.drand.sh" => new HttpResponseMessage(HttpStatusCode.InternalServerError),
            "api2.drand.sh" => throw new HttpRequestException("connection refused"),
            _ => Ok(ValidBody),
        });

        var result = await CreateClient(handler, Later).GetRoundAsync(Quicknet, Round, TestContext.Current.CancellationToken);

        Assert.IsType<BeaconResult.Available>(result);
        Assert.Equal(Hosts, handler.RequestedHosts);
    }

    [Fact]
    public async Task GetRound_EndpointTimesOut_FallsBackToNextEndpoint()
    {
        var handler = new StubHandler(request => request.RequestUri!.Host == "api.drand.sh"
            ? throw new TaskCanceledException("timeout", new TimeoutException())
            : Ok(ValidBody));

        var result = await CreateClient(handler, Later).GetRoundAsync(Quicknet, Round, TestContext.Current.CancellationToken);

        Assert.IsType<BeaconResult.Available>(result);
    }

    [Fact]
    public async Task GetRound_EndpointsDisagree_Fails()
    {
        // A different but self-consistent round: valid on its own, so only the comparison can catch it.
        var otherSignature = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(48));
        var otherBody = $$"""{"round":{{Round}},"signature":"{{otherSignature}}"}""";
        var handler = new StubHandler(request => request.RequestUri!.Host == "api.drand.sh" ? Ok(ValidBody) : Ok(otherBody));

        var result = await CreateClient(handler, Later).GetRoundAsync(Quicknet, Round, TestContext.Current.CancellationToken);

        var failed = Assert.IsType<BeaconResult.Failed>(result);
        Assert.Contains("disagree", failed.Reason);
        Assert.Equal(Hosts[..2], handler.RequestedHosts);
    }

    [Fact]
    public async Task GetRound_RandomnessDoesNotMatchSignature_RejectsThatEndpoint()
    {
        var badRandomness = new string('0', 64);
        var badBody = $$"""{"round":{{Round}},"randomness":"{{badRandomness}}","signature":"{{Signature}}"}""";
        var handler = new StubHandler(request => request.RequestUri!.Host == "api.drand.sh" ? Ok(badBody) : Ok(ValidBody));

        var result = await CreateClient(handler, Later).GetRoundAsync(Quicknet, Round, TestContext.Current.CancellationToken);

        // The bad response is skipped; the next two endpoints agree.
        Assert.IsType<BeaconResult.Available>(result);
        Assert.Equal(Hosts[..3], handler.RequestedHosts);
    }

    public static TheoryData<string, string> InvalidBodies => new()
    {
        { $$"""{"round":{{Round}},"randomness":"{{new string('0', 64)}}","signature":"{{Signature}}"}""", "randomness doesn't match" },
        { $$"""{"round":999999,"randomness":"{{Randomness}}","signature":"{{Signature}}"}""", "returned round 999999" },
        { $$"""{"round":{{Round}},"randomness":"{{Randomness}}"}""", "signature is missing" },
        { $$"""{"round":{{Round}},"signature":"not hex"}""", "signature is missing or not hex" },
        { $$"""{"round":{{Round}},"randomness":"xyz","signature":"{{Signature}}"}""", "randomness is not hex" },
        { "<html>oops</html>", "not valid JSON" },
        { "null", "response is empty" },
    };

    [Theory]
    [MemberData(nameof(InvalidBodies))]
    public async Task GetRound_InvalidResponseFromEveryEndpoint_Fails(string body, string expectedReason)
    {
        var handler = new StubHandler(_ => Ok(body));

        var result = await CreateClient(handler, Later).GetRoundAsync(Quicknet, Round, TestContext.Current.CancellationToken);

        var failed = Assert.IsType<BeaconResult.Failed>(result);
        Assert.Contains(expectedReason, failed.Reason);
        Assert.Equal(Hosts, handler.RequestedHosts);
    }

    [Fact]
    public async Task GetRound_OnlyOneEndpointReturnsRound_Fails()
    {
        var handler = new StubHandler(request => request.RequestUri!.Host == "api.drand.sh"
            ? Ok(ValidBody)
            : new HttpResponseMessage(HttpStatusCode.BadGateway));

        var result = await CreateClient(handler, Later).GetRoundAsync(Quicknet, Round, TestContext.Current.CancellationToken);

        var failed = Assert.IsType<BeaconResult.Failed>(result);
        Assert.Contains("Only api.drand.sh returned round", failed.Reason);
        Assert.Contains("api2.drand.sh: HTTP 502", failed.Reason);
    }

    [Fact]
    public async Task GetRound_FailureReason_DoesNotIncludeResponseBody()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent("secret-looking-body"),
        });

        var result = await CreateClient(handler, Later).GetRoundAsync(Quicknet, Round, TestContext.Current.CancellationToken);

        var failed = Assert.IsType<BeaconResult.Failed>(result);
        Assert.DoesNotContain("secret-looking-body", failed.Reason);
        Assert.All(Hosts, host => Assert.Contains($"{host}: HTTP 500", failed.Reason));
    }

    [Fact]
    public async Task GetRound_BeforeRoundTime_IsNotYetAvailableWithoutRequesting()
    {
        var handler = new StubHandler(_ => Ok(ValidBody));

        var result = await CreateClient(handler, RoundTime.AddTicks(-1))
            .GetRoundAsync(Quicknet, Round, TestContext.Current.CancellationToken);

        Assert.Equal(new BeaconResult.NotYetAvailable(RoundTime), result);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task GetRound_TooEarly_IsNotYetAvailable()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage((HttpStatusCode)425));

        var result = await CreateClient(handler, Later).GetRoundAsync(Quicknet, Round, TestContext.Current.CancellationToken);

        Assert.Equal(new BeaconResult.NotYetAvailable(RoundTime), result);
    }

    [Fact]
    public async Task GetRound_NotFoundWithinGracePeriod_IsNotYetAvailable()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var now = RoundTime.AddSeconds(Quicknet.GracePeriodSeconds - 1);

        var result = await CreateClient(handler, now).GetRoundAsync(Quicknet, Round, TestContext.Current.CancellationToken);

        Assert.Equal(new BeaconResult.NotYetAvailable(RoundTime), result);
    }

    [Fact]
    public async Task GetRound_NotFoundAfterGracePeriod_Fails()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var now = RoundTime.AddSeconds(Quicknet.GracePeriodSeconds);

        var result = await CreateClient(handler, now).GetRoundAsync(Quicknet, Round, TestContext.Current.CancellationToken);

        var failed = Assert.IsType<BeaconResult.Failed>(result);
        Assert.Contains("HTTP 404", failed.Reason);
    }

    [Fact]
    public async Task GetRound_Cancelled_Throws()
    {
        using var cts = new CancellationTokenSource();
        var handler = new StubHandler(_ =>
        {
            cts.Cancel();
            cts.Token.ThrowIfCancellationRequested();
            return Ok(ValidBody);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => CreateClient(handler, Later).GetRoundAsync(Quicknet, Round, cts.Token));
    }

    [Fact]
    public void AddBeaconClients_ResolvesDrandClient()
    {
        using var provider = new ServiceCollection().AddBeaconClients().BuildServiceProvider();

        Assert.IsType<DrandBeaconClient>(provider.GetRequiredService<IBeaconClient<DrandBeacon>>());
        Assert.Same(TimeProvider.System, provider.GetRequiredService<TimeProvider>());
    }

    private static DrandBeaconClient CreateClient(StubHandler handler, DateTimeOffset now)
        => new(new HttpClient(handler), new FixedTimeProvider(now));

    private static HttpResponseMessage Ok(string body)
        => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        public string[] RequestedHosts => [.. Requests.Select(r => r.Host)];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(respond(request));
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
