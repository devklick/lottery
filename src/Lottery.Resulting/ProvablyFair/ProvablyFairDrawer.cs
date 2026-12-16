using System.Security.Cryptography;

using Lottery.DB.Entities.Dbo;
using Lottery.DB.Entities.Ref;
using Lottery.Resulting.ProvablyFair.Beacon;
using Lottery.Resulting.ProvablyFair.Encryption;

namespace Lottery.Resulting.ProvablyFair;

/// <summary>
/// Draws the winning numbers for a game with a provably fair draw (see docs/provably-fair.md): fetches and verifies
/// the beacon round, decrypts the seed and checks it against the commitment, then draws.
///
/// Has no database access: it's given a loaded game (with its draw, secret, enabled selections and prizes), and
/// returns what to save. Only the resulting service can use it, as only it has the private key.
/// </summary>
public sealed class ProvablyFairDrawer(IBeaconClient<DrandBeacon> drandClient, SeedDecryptor decryptor)
{
    /// <summary>
    /// Draws the game's winning numbers.
    /// </summary>
    /// <param name="game">
    /// The game, with its <see cref="Game.Draw"/> and <see cref="GameDraw.Secret"/>, its enabled selections, and its
    /// prizes loaded.
    /// </param>
    /// <param name="cancellationToken">Cancels fetching the beacon round.</param>
    /// <exception cref="ArgumentException">The game has no draw (a legacy game, which isn't drawn here).</exception>
    public async Task<DrawOutcome> DrawAsync(Game game, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(game);
        var draw = game.Draw ?? throw new ArgumentException($"Game {game.Id} has no provably fair draw", nameof(game));

        if (draw.Secret is not { } secret)
        {
            return new DrawOutcome.IntegrityFailed($"Game {game.Id} has no encrypted seed");
        }

        // Checked before anything else, so a game that can never be drawn is reported straight away, rather than
        // only once its round is available.
        if (CheckConfiguration(game, out var selectionNumbers, out var count) is { } invalidConfiguration)
        {
            return invalidConfiguration;
        }

        // The round first: it's usually the reason a game can't be drawn yet (it's checked every iteration until the
        // round is published), and the seed shouldn't be decrypted until it's about to be used.
        var beaconResult = await GetRoundAsync(DrawAlgorithms.Get(draw.AlgorithmVersion).Beacon, draw.BeaconRound, cancellationToken);
        BeaconRound round;
        switch (beaconResult)
        {
            case BeaconResult.Available available:
                round = available.Round;
                break;
            case BeaconResult.NotYetAvailable notYet:
                return new DrawOutcome.NotReady(notYet.PublishedAt);
            case BeaconResult.Failed failed:
                return new DrawOutcome.BeaconFailed(failed.Reason);
            default:
                throw new InvalidOperationException($"Unexpected beacon result {beaconResult.GetType().Name}");
        }

        byte[] seed = [];
        try
        {
            // Before drawing: a seed that doesn't match the commitment must never be used, not even to draw numbers
            // that are then thrown away.
            if (DecryptAndCheckSeed(game, draw, secret, out seed) is { } invalidSeed)
            {
                return invalidSeed;
            }

            var winningNumbers = ProvablyFairDraw.Draw(game.Id, seed, round.Randomness, selectionNumbers, count);

            return new DrawOutcome.Drawn(winningNumbers, new DrawReveal(
                Seed: Convert.ToHexStringLower(seed),
                BeaconRandomness: Convert.ToHexStringLower(round.Randomness),
                BeaconSignature: Convert.ToHexStringLower(round.Signature)));
        }
        finally
        {
            // The hex copy in the reveal can't be wiped, but it's about to be published.
            CryptographicOperations.ZeroMemory(seed);
        }
    }

    /// <summary>
    /// Checks a game's draw inputs without drawing it, as when the game opens and closes: it has its encrypted seed,
    /// which decrypts and matches the commitment, and its configuration can be drawn.
    /// </summary>
    /// <param name="game">The game, loaded as for <see cref="DrawAsync"/>.</param>
    /// <returns>Why the check failed, or null if it passed.</returns>
    /// <exception cref="ArgumentException">The game has no draw.</exception>
    public DrawOutcome.IntegrityFailed? CheckInputs(Game game)
    {
        ArgumentNullException.ThrowIfNull(game);
        var draw = game.Draw ?? throw new ArgumentException($"Game {game.Id} has no provably fair draw", nameof(game));

        if (draw.Secret is not { } secret)
        {
            return new DrawOutcome.IntegrityFailed($"Game {game.Id} has no encrypted seed");
        }

        if (CheckConfiguration(game, out _, out _) is { } invalidConfiguration)
        {
            return invalidConfiguration;
        }

        byte[] seed = [];
        try
        {
            return DecryptAndCheckSeed(game, draw, secret, out seed);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(seed);
        }
    }

    /// <summary>
    /// Decrypts a game's seed to reveal it when the game is voided, whether or not it matches the commitment (if it
    /// doesn't, revealing it shows that). Returns null if the game has no encrypted seed, or it can't be decrypted.
    /// </summary>
    /// <returns>The seed as lowercase hex, to store as <c>GameDraw.RevealedSeed</c>, or null.</returns>
    public string? TryDecryptSeedToReveal(Game game)
    {
        if (game.Draw?.Secret is not { } secret) return null;

        byte[] seed = [];
        try
        {
            seed = decryptor.Decrypt(secret.EncryptedSeed, secret.KeyId);
            return Convert.ToHexStringLower(seed);
        }
        catch (CryptographicException)
        {
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(seed);
        }
    }

    /// <summary>
    /// Checks the game can be drawn: it has a top prize, and at least as many enabled selections as the top prize's
    /// match count. Returns why not, or null if it can.
    /// </summary>
    private static DrawOutcome.IntegrityFailed? CheckConfiguration(Game game, out List<int> selectionNumbers, out int count)
    {
        selectionNumbers = game.Selections
            .Where(s => s.State == ItemState.Enabled)
            .Select(s => s.SelectionNumber)
            .ToList();
        count = 0;

        var topPrize = game.Prizes.FirstOrDefault(p => p.Position == 1 && p.State == ItemState.Enabled);
        if (topPrize is null)
        {
            return new DrawOutcome.IntegrityFailed($"Game {game.Id} has no top prize");
        }

        count = topPrize.NumberMatchCount;
        if (count < 1 || selectionNumbers.Count < count)
        {
            return new DrawOutcome.IntegrityFailed(
                $"Game {game.Id} can't be drawn: {selectionNumbers.Count} enabled selections, but {count} numbers to draw");
        }

        return null;
    }

    /// <summary>
    /// Decrypts the seed and checks it against the commitment. Returns why it failed, or null if it passed. The caller
    /// must wipe <paramref name="seed"/>, which is empty unless decryption succeeded.
    /// </summary>
    private DrawOutcome.IntegrityFailed? DecryptAndCheckSeed(Game game, GameDraw draw, GameDrawSecret secret, out byte[] seed)
    {
        seed = [];
        try
        {
            seed = decryptor.Decrypt(secret.EncryptedSeed, secret.KeyId);
        }
        catch (CryptographicException)
        {
            // The exception's message isn't included: it's ours, and safe, but there's no need to rely on that.
            return new DrawOutcome.IntegrityFailed($"Game {game.Id}'s seed can't be decrypted with key {secret.KeyId}");
        }

        return ProvablyFairDraw.Commit(game.Id, seed) == draw.Commitment
            ? null
            : new DrawOutcome.IntegrityFailed($"Game {game.Id}'s seed doesn't match its commitment");
    }

    private Task<BeaconResult> GetRoundAsync(RandomnessBeacon beacon, string round, CancellationToken cancellationToken)
        => beacon switch
        {
            DrandBeacon drand => drandClient.GetRoundAsync(drand, round, cancellationToken),
            _ => throw new NotSupportedException($"No client for beacon {beacon.GetType().Name}"),
        };
}
