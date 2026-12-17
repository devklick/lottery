using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Lottery.Resulting.ProvablyFair;

/// <summary>
/// The commitment and draw of version 1 of the provably fair algorithm (<c>V1DrandQuicknet</c>), exactly as defined in
/// <c>docs/provably-fair.md</c>. Any change to the output for the same inputs requires a new algorithm version, so
/// that existing draws remain verifiable.
///
/// Pure and deterministic: the same inputs always give the same output. The randomness comes from the inputs: the
/// secret seed (see <see cref="Seeding.ISeedGenerator"/>) and the beacon's randomness.
/// </summary>
public static class ProvablyFairDraw
{
    /// <summary>
    /// The length of a seed, in bytes.
    /// </summary>
    public const int SeedLength = 32;

    /// <summary>
    /// The length of the beacon's randomness, in bytes.
    /// </summary>
    public const int BeaconRandomnessLength = 32;

    /// <summary>
    /// The label that separates the word stream's HMAC messages from any other use of the key.
    /// </summary>
    private static ReadOnlySpan<byte> StreamLabel => "lottery-draw-v1"u8;

    /// <summary>
    /// Calculates the commitment to a game's seed: <c>hex(SHA-256(gameId ‖ seed))</c>.
    ///
    /// Published when the game is created. Including the game id ties the commitment to this game, so a commitment
    /// or seed can't be moved to another game.
    /// </summary>
    public static string Commit(Guid gameId, ReadOnlySpan<byte> seed)
    {
        EnsureLength(seed, SeedLength, nameof(seed));

        byte[] input = [.. GetGameIdBytes(gameId), .. seed];
        try
        {
            return Convert.ToHexStringLower(SHA256.HashData(input));
        }
        finally
        {
            // The input contains a copy of the seed
            CryptographicOperations.ZeroMemory(input);
        }
    }

    /// <summary>
    /// Draws the winning numbers.
    /// </summary>
    /// <param name="gameId">The game's id.</param>
    /// <param name="seed">The game's secret seed (<see cref="SeedLength"/> bytes).</param>
    /// <param name="beaconRandomness">The beacon's randomness for the game's round (<see cref="BeaconRandomnessLength"/> bytes).</param>
    /// <param name="selectionNumbers">The numbers that can be drawn: the game's enabled selection numbers, in any order.</param>
    /// <param name="count">How many numbers to draw: the top prize's match count.</param>
    /// <returns>The winning numbers, in draw order (the order is part of the result).</returns>
    public static IReadOnlyList<int> Draw(
        Guid gameId,
        ReadOnlySpan<byte> seed,
        ReadOnlySpan<byte> beaconRandomness,
        IEnumerable<int> selectionNumbers,
        int count)
    {
        EnsureLength(seed, SeedLength, nameof(seed));
        EnsureLength(beaconRandomness, BeaconRandomnessLength, nameof(beaconRandomness));
        ArgumentNullException.ThrowIfNull(selectionNumbers);

        // 1. Order the selection numbers ascending. The shuffle works by position, so every implementation must
        //    start from the same order, whatever order the numbers were loaded in.
        int[] numbers = [.. selectionNumbers.Order()];
        if (numbers.Distinct().Count() != numbers.Length)
        {
            throw new ArgumentException("The selection numbers must be unique.", nameof(selectionNumbers));
        }
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, numbers.Length);

        // 2. Derive the key from both inputs: key = HMAC-SHA256(key: seed, message: beaconRandomness ‖ gameId).
        //    Nobody can know it until both the seed and the beacon's randomness exist.
        byte[] message = [.. beaconRandomness, .. GetGameIdBytes(gameId)];
        byte[] key = HMACSHA256.HashData(seed, message);
        try
        {
            // 3. The stream of words, derived from the key.
            var stream = new WordStream(key);

            // 4 and 5. Partial Fisher-Yates shuffle: for each position, swap in one of the numbers not yet drawn,
            //    chosen uniformly.
            for (var i = 0; i < count; i++)
            {
                var j = i + (int)Uniform(stream.Next, (uint)(numbers.Length - i));
                (numbers[i], numbers[j]) = (numbers[j], numbers[i]);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }

        // 6. The winning numbers, in draw order.
        return numbers[..count];
    }

    /// <summary>
    /// Returns an integer in <c>[0, m)</c>, with every value equally likely, using as many words as needed.
    ///
    /// Taking <c>word mod m</c> directly would favour some values, as 2^32 is generally not a multiple of
    /// <paramref name="m"/>. So words at or above <c>limit</c> (the largest multiple of <paramref name="m"/> that fits
    /// in 32 bits) are discarded. Always uses at least one word, even when <paramref name="m"/> is 1.
    ///
    /// Internal, so tests can supply words that are discarded (which is too rare to occur in the test vectors).
    /// </summary>
    internal static uint Uniform(Func<uint> nextWord, uint m)
    {
        ArgumentOutOfRangeException.ThrowIfZero(m);

        const ulong range = 1UL << 32;
        var limit = range - (range % m);
        while (true)
        {
            var word = nextWord();
            if (word < limit)
            {
                return word % m;
            }
        }
    }

    /// <summary>
    /// The UTF-8 bytes of the game id's lowercase, hyphenated form (e.g. <c>0f8fad5b-d9cb-469f-a165-70867728950e</c>).
    /// </summary>
    private static byte[] GetGameIdBytes(Guid gameId) => Encoding.UTF8.GetBytes(gameId.ToString("D"));

    private static void EnsureLength(ReadOnlySpan<byte> value, int length, string paramName)
    {
        if (value.Length != length)
        {
            throw new ArgumentException($"Must be {length} bytes, but is {value.Length}.", paramName);
        }
    }

    /// <summary>
    /// The stream of 32-bit words derived from the key: block <c>i</c> (from 0) is
    /// <c>HMAC-SHA256(key, "lottery-draw-v1" ‖ uint32_be(i))</c>, and each 32-byte block is read as eight unsigned
    /// 32-bit big-endian words, in order. Each word is returned once.
    /// </summary>
    internal sealed class WordStream(byte[] key)
    {
        private const int BlockLength = 32;
        private const int WordLength = 4;

        private readonly byte[] _block = new byte[BlockLength];
        private uint _blockIndex;
        private int _offset = BlockLength; // The current block is used up, so the first call generates block 0

        public uint Next()
        {
            if (_offset == BlockLength)
            {
                Span<byte> message = stackalloc byte[StreamLabel.Length + sizeof(uint)];
                StreamLabel.CopyTo(message);
                BinaryPrimitives.WriteUInt32BigEndian(message[StreamLabel.Length..], _blockIndex);
                HMACSHA256.HashData(key, message, _block);
                _blockIndex = checked(_blockIndex + 1);
                _offset = 0;
            }

            var word = BinaryPrimitives.ReadUInt32BigEndian(_block.AsSpan(_offset, WordLength));
            _offset += WordLength;
            return word;
        }
    }
}
