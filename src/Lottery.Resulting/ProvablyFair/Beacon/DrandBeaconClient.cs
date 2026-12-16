using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lottery.Resulting.ProvablyFair.Beacon;

/// <summary>
/// Fetches rounds of a drand network from its public HTTP endpoints, using the v1 API
/// (<c>&lt;endpoint&gt;/&lt;chain hash&gt;/public/&lt;round&gt;</c>).
///
/// <para>
/// Endpoints are tried in order. A round is only returned once two endpoints have returned it and agree on it,
/// and each response is checked first (it's for the requested round, and its randomness is the SHA-256 of its
/// signature). An endpoint that fails or returns invalid data is skipped, and the next one tried. If any two
/// endpoints disagree, the round is rejected.
/// </para>
/// <para>
/// This doesn't yet verify the BLS signature against the network's public key, so it relies on the endpoints
/// agreeing. Anyone can verify the signature later, as the round and signature are published with the result.
/// </para>
/// </summary>
public sealed class DrandBeaconClient(HttpClient client, TimeProvider time) : IBeaconClient<DrandBeacon>
{
    /// <summary>
    /// The number of endpoints that must return the same round before it's used.
    /// </summary>
    internal const int RequiredAgreeingEndpoints = 2;

    // drand's relays return 425 Too Early for a round that hasn't been published yet.
    private const int TooEarly = 425;

    public async Task<BeaconResult> GetRoundAsync(DrandBeacon beacon, string round, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(beacon);

        var roundTime = beacon.GetRoundTime(round);
        var now = time.GetUtcNow();

        // The round can't exist before its publish time, so don't ask for it.
        if (now < roundTime)
        {
            return new BeaconResult.NotYetAvailable(roundTime);
        }

        // Some relays return 404 rather than 425 for a round they don't have yet, so shortly after the publish time
        // a 404 means "not yet". After that, it's a failure.
        var withinGracePeriod = now < roundTime.AddSeconds(beacon.GracePeriodSeconds);

        BeaconRound? first = null;
        Uri? firstEndpoint = null;
        var notYetAvailable = false;
        var failures = new List<string>();

        foreach (var endpoint in beacon.Endpoints)
        {
            var result = await FetchFromEndpointAsync(beacon, endpoint, round, withinGracePeriod, cancellationToken);
            switch (result)
            {
                case BeaconResult.Available { Round: var fetched } when first is null:
                    first = fetched;
                    firstEndpoint = endpoint;
                    break;

                case BeaconResult.Available { Round: var fetched }:
                    // Two valid responses: they must be the same round. A relay that serves a different signature is
                    // either broken or malicious, and we can't tell which response is right, so reject the round.
                    return Agree(first!, fetched)
                        ? new BeaconResult.Available(first!)
                        : new BeaconResult.Failed(
                            $"Endpoints disagree on round {round}: {firstEndpoint!.Host} and {endpoint.Host} returned different signatures");

                case BeaconResult.NotYetAvailable:
                    notYetAvailable = true;
                    break;

                case BeaconResult.Failed { Reason: var reason }:
                    failures.Add($"{endpoint.Host}: {reason}");
                    break;
            }
        }

        if (notYetAvailable)
        {
            return new BeaconResult.NotYetAvailable(roundTime);
        }

        if (first is not null)
        {
            failures.Insert(0, $"Only {firstEndpoint!.Host} returned round {round}, and {RequiredAgreeingEndpoints} endpoints must agree");
        }

        return new BeaconResult.Failed(string.Join("; ", failures));
    }

    /// <summary>
    /// Fetches the round from a single endpoint, and checks the response.
    /// Returns <see cref="BeaconResult.Failed"/> for anything other than a valid round, including network errors and
    /// timeouts. The reason never includes the response body, which comes from a third party.
    /// </summary>
    private async Task<BeaconResult> FetchFromEndpointAsync(
        DrandBeacon beacon, Uri endpoint, string round, bool withinGracePeriod, CancellationToken cancellationToken)
    {
        var url = new Uri($"{endpoint.AbsoluteUri.TrimEnd('/')}/{beacon.ChainHash}/public/{round}");

        try
        {
            using var response = await client.GetAsync(url, cancellationToken);

            switch ((int)response.StatusCode)
            {
                case (int)HttpStatusCode.OK:
                    var body = await response.Content.ReadFromJsonAsync(DrandJsonContext.Default.DrandRoundResponse, cancellationToken);
                    return Parse(body, round);

                case TooEarly:
                case (int)HttpStatusCode.NotFound when withinGracePeriod:
                    return new BeaconResult.NotYetAvailable(beacon.GetRoundTime(round));

                default:
                    return new BeaconResult.Failed($"HTTP {(int)response.StatusCode}");
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // HttpClient's own timeout, rather than the caller cancelling.
            return new BeaconResult.Failed("timed out");
        }
        catch (HttpRequestException ex)
        {
            return new BeaconResult.Failed($"request failed ({ex.HttpRequestError})");
        }
        catch (JsonException)
        {
            return new BeaconResult.Failed("response is not valid JSON");
        }
    }

    /// <summary>
    /// Checks a response and converts it to a <see cref="BeaconRound"/>.
    /// The randomness is always computed from the signature: if the response includes it, it must match.
    /// </summary>
    internal static BeaconResult Parse(DrandRoundResponse? response, string round)
    {
        if (response is null)
        {
            return new BeaconResult.Failed("response is empty");
        }

        // Guards against a relay serving the wrong round (e.g. the latest round, or a cached one).
        var returnedRound = response.Round.ToString(CultureInfo.InvariantCulture);
        if (returnedRound != round)
        {
            return new BeaconResult.Failed($"returned round {returnedRound}, expected {round}");
        }

        if (!TryParseHex(response.Signature, out var signature))
        {
            return new BeaconResult.Failed("signature is missing or not hex");
        }

        var randomness = SHA256.HashData(signature);

        if (response.Randomness is not null)
        {
            if (!TryParseHex(response.Randomness, out var returnedRandomness))
            {
                return new BeaconResult.Failed("randomness is not hex");
            }

            if (!returnedRandomness.AsSpan().SequenceEqual(randomness))
            {
                return new BeaconResult.Failed("randomness doesn't match SHA-256 of the signature");
            }
        }

        return new BeaconResult.Available(new BeaconRound(round, randomness, signature));
    }

    private static bool Agree(BeaconRound a, BeaconRound b)
        => a.Round == b.Round
           && a.Signature.AsSpan().SequenceEqual(b.Signature)
           && a.Randomness.AsSpan().SequenceEqual(b.Randomness);

    private static bool TryParseHex(string? hex, out byte[] bytes)
    {
        bytes = [];
        if (string.IsNullOrEmpty(hex) || hex.Length % 2 != 0)
        {
            return false;
        }

        try
        {
            bytes = Convert.FromHexString(hex);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}

/// <summary>
/// A round, as returned by drand's v1 API, e.g.
/// <c>{"round":1000000,"randomness":"b22a…","signature":"83ad…"}</c>.
/// </summary>
internal sealed record DrandRoundResponse(ulong Round, string? Randomness, string? Signature);

[JsonSerializable(typeof(DrandRoundResponse))]
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
internal sealed partial class DrandJsonContext : JsonSerializerContext;
