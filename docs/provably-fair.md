# Provably fair draws

This document specifies how the winning numbers of a game are drawn, and how anyone can verify
that a draw was fair. It is the source of truth: the implementation must match it exactly, and any
change to it requires a new [algorithm version](#versioning).

## Guarantees

For every game drawn with a published algorithm version:

1. **The result could not be known in advance, by anyone, including the operator.** The draw is
   derived from two inputs: a secret seed chosen by the operator when the game is created, and a
   public random value (a *randomness beacon* output) that is not published until the game's draw time.
   Before the draw time, nobody has the beacon output; until the reveal, nobody but the operator has the seed.
2. **The operator could not choose or change the inputs after the fact.** A hash of the seed (the
   *commitment*) and the beacon output to be used (the *round*) are both published when the game is
   created, before any entries are made.
3. **Anyone can verify the result.** After the draw, the seed is revealed. Anyone can check it against
   the commitment, fetch the beacon output independently, and recompute the winning numbers.

These guarantees do not apply to games without a draw record (created before provably fair draws were
introduced) or to games resulted manually; see [Exclusions](#exclusions).

## Terminology and encodings

| Term | Definition |
|---|---|
| `‖` | Byte concatenation. |
| **Game id** | The game's UUID. Encoded as the UTF-8 bytes of its lowercase, hyphenated 36-character form, e.g. `0f8fad5b-d9cb-469f-a165-70867728950e`. Written `gameId` below. |
| **Seed** | 32 bytes from a cryptographically secure random number generator, generated per game and never reused. |
| **Hex** | Lowercase hexadecimal, without prefix. All published hashes, seeds and beacon values are hex. Before being used as algorithm inputs, hex values are decoded to their raw bytes. |
| **Round** | The identifier of a single output of the randomness beacon. For drand, a positive integer, published as a decimal string. |
| **Beacon randomness** | The 32-byte random value of the round. |
| **Selection numbers** | The numbers that can be drawn: the game's *enabled* selection numbers at draw time, which are published with the game. |
| **Count** | How many numbers are drawn: the number-match count of the game's position 1 (top) prize. |

## Version 1 (`V1DrandQuicknet`)

The stored and published version number is `1`.

### Randomness beacon

[drand](https://drand.love) **quicknet**. These values are fixed for the lifetime of the network and are
pinned by this version (they can be confirmed at `<endpoint>/<chain hash>/info`):

| Parameter | Value |
|---|---|
| Chain hash | `52db9ba70e0cc0f6eaf7803dd07447a1f5477735fd3f661792ba94600c84e971` |
| Public key | `83cf0f2896adee7eb8b5f01fcad3912212c437e0073e911fb90022d3e760183c8c4b450b6a0a6c3ac6a5776a2d1064510d1fec758c921cc22b0e17e63aaf4bcb5ed66304de9cf809bd274ca73bab4af5a6e9c76a4bc09e76eae8991ef5ece45a` |
| Scheme | `bls-unchained-g1-rfc9380` |
| Genesis time | `1692803367` (2023-08-23T15:09:27Z), the publication time of round 1 |
| Period | 3 seconds |

A round consists of its number, its `signature` and its `randomness`. For this network,
`randomness = SHA-256(signature)`.

**Where rounds come from.** How a round is fetched isn't part of the algorithm: a round can be obtained from
any source (a public endpoint, another relay, or your own drand node), and is valid as long as it verifies
against the parameters above. Changing endpoints or API versions doesn't change the algorithm version, and
doesn't affect the verifiability of existing draws.

For example, the operator currently fetches rounds from drand's v1 HTTP API, at
`<endpoint>/<chain hash>/public/<round>` (which returns the `randomness` and `signature` as hex), using these
endpoints:

- `https://api.drand.sh`, `https://api2.drand.sh` and `https://api3.drand.sh`, run by the drand team
- `https://drand.cloudflare.com`, run by Cloudflare

**Choosing the round.** The round is the first round published at or after the game's draw time `T`
(as a Unix time in seconds, which may be fractional):

```
round = ceil((T − genesis) / period) + 1
```

Round `r` is published at `genesis + (r − 1) × period`. For example, a draw time of
`2026-12-20T20:00:00Z` gives round `34997812` (published at exactly that time), and
`2026-12-20T20:00:01Z` gives round `34997813` (published at `20:00:03Z`).

### Commitment

```
commitment = hex(SHA-256(gameId ‖ seed))
```

### Draw

Inputs: `gameId`, `seed` (32 bytes), `beaconRandomness` (32 bytes), the selection numbers, and `count`.

1. **Order the selection numbers** ascending into a list `a` of length `n`. `count` must not exceed `n`.
2. **Derive the key:**
   ```
   key = HMAC-SHA256(key: seed, message: beaconRandomness ‖ gameId)
   ```
3. **Generate a stream of 32-bit words.** For block index `i = 0, 1, 2, …`:
   ```
   block_i = HMAC-SHA256(key: key, message: "lottery-draw-v1" ‖ uint32_be(i))
   ```
   where `"lottery-draw-v1"` is the ASCII bytes of that string and `uint32_be(i)` is `i` as 4 big-endian
   bytes. Each 32-byte block yields eight words: bytes 0–3, 4–7, …, 28–31, each read as an unsigned
   32-bit big-endian integer. Words are consumed in order, block after block, and each word is used at most once.
4. **Pick unbiased indexes.** `uniform(m)`, for `1 ≤ m < 2³²`, returns an integer in `[0, m)`:
   ```
   limit = 2³² − (2³² mod m)
   repeat: x = next word; if x < limit, return x mod m
   ```
   Words at or above `limit` are discarded, so every result is equally likely. Every call consumes at
   least one word, including when `m = 1`.
5. **Partially shuffle.** For `i = 0` to `count − 1`:
   ```
   j = i + uniform(n − i)
   swap a[i] and a[j]
   ```
6. **The winning numbers** are `a[0]` to `a[count − 1]`, in that order (the *draw order*).

## Lifecycle

### Game created

1. Generate the seed in memory.
2. Calculate and store the commitment.
3. Encrypt the seed and store only the ciphertext. The plain seed is discarded from memory and is never
   logged, returned by the API, or stored in plain text before the reveal.
4. Calculate and store the round from the game's draw time.
5. Store the algorithm version.

**Published from creation:** algorithm version, commitment, round.

### Game edited

While a game is in the future state its draw time may change. The round is then recalculated from the
new draw time. The seed and commitment do not change. Once the game has opened, none of the draw's inputs
can change: its times (and so its round), its selection numbers, and its prizes (the top prize's match count
is how many numbers are drawn). The round is therefore fixed before any entries are made.

Entries can be made and changed only while the game is open: never after it closes, as its round may then be
published.

### Game opens and closes

Before the round can be published, the game's inputs are checked, so that any problem with them is found
while nobody can know the result (see [Operator commitments](#operator-commitments)):

- the seed can be decrypted, and matches the commitment;
- the game's configuration can be drawn: it has a top prize, and at least as many enabled selection
  numbers as the top prize's match count.

The checks run when the game opens and again when it closes. A game that fails them is voided.
(Running them at opening as well matters when a game closes at its draw time, as the round is then
published at the same moment it closes.)

### Draw

The draw happens when the round has been published (at or shortly after the game's draw time). Until
then, resulting waits and retries. If the round can't be fetched and verified within **7 days** of the
draw time, the game is voided.

1. Fetch the round from a public endpoint and verify it (see [Verification](#verification), steps 2 and 3).
2. Decrypt the seed and check it against the commitment. This was already checked when the game opened
   and closed, so a failure here indicates corruption or tampering since then: the game is voided, and
   is not drawn.
3. Calculate the winning numbers.
4. In one transaction, store the results and the revealed seed, the beacon randomness and signature,
   assign prizes, and mark the game as resulted.

**Published after the draw:** revealed seed, beacon randomness, beacon signature, and the winning numbers in
draw order.

## Verification

Anyone can verify a resulted game:

1. **The seed was committed to before entries:** `hex(SHA-256(gameId ‖ revealedSeed))` equals the
   commitment that was published when the game was created.
2. **The beacon value is genuine:** fetch the round independently from any drand endpoint (or run a
   drand client), check it matches the published randomness and signature, and verify the signature
   against the pinned public key using drand's verification for the `bls-unchained-g1-rfc9380` scheme
   (e.g. with an official drand client library).
3. **The randomness matches the signature:** `randomness = SHA-256(signature)`.
4. **The round was fixed by the draw time:** recompute the round from the game's draw time.
5. **The numbers were drawn correctly:** recompute the draw from the revealed seed, the beacon randomness,
   the game id, the game's selection numbers and the top prize's match count, and compare with the
   published winning numbers.

## Reference implementation

A minimal implementation of the commitment and draw, in Python using only the standard library. It
produces the [test vectors](#test-vectors) below.

```python
import hashlib
import hmac

STREAM_LABEL = b"lottery-draw-v1"


def game_id_bytes(game_id: str) -> bytes:
    return game_id.lower().encode("utf-8")


def commitment(game_id: str, seed: bytes) -> str:
    return hashlib.sha256(game_id_bytes(game_id) + seed).hexdigest()


def draw(game_id: str, seed: bytes, beacon_randomness: bytes, selection_numbers: list[int], count: int) -> list[int]:
    numbers = sorted(selection_numbers)
    if count > len(numbers):
        raise ValueError("count exceeds number of selections")

    key = hmac.new(seed, beacon_randomness + game_id_bytes(game_id), hashlib.sha256).digest()

    def words():
        block = 0
        while True:
            data = hmac.new(key, STREAM_LABEL + block.to_bytes(4, "big"), hashlib.sha256).digest()
            for offset in range(0, 32, 4):
                yield int.from_bytes(data[offset:offset + 4], "big")
            block += 1

    stream = words()

    def uniform(n: int) -> int:
        limit = 2**32 - (2**32 % n)
        while True:
            x = next(stream)
            if x < limit:
                return x % n

    for i in range(count):
        j = i + uniform(len(numbers) - i)
        numbers[i], numbers[j] = numbers[j], numbers[i]

    return numbers[:count]
```

## Test vectors

Every implementation (the application, and any independent verifier) must reproduce these exactly.

**Vector 1** uses real quicknet round `1000000` (published 2023-09-27T08:29:24Z), whose randomness can be
fetched from any endpoint.

| Input | Value |
|---|---|
| Game id | `0f8fad5b-d9cb-469f-a165-70867728950e` |
| Seed | `000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f` |
| Beacon randomness | `b22aad4794f7451896f7a371aa46106fd84d919f3f569acd5b2fddf1d1440af3` |
| Beacon signature | `83ad29e4c409f9470fc2ef02f90214df49e02b441a1a241a82d622d9f608ef98fd8b11a029f1bee9d9e83b45088abe72` |
| Selection numbers | 1 to 50 |
| Count | 5 |
| **Commitment** | `ee5864f240de352dc198f43372a23bd92efb5621397fb7a1eb566b8a7aaf52ae` |
| **Winning numbers** (draw order) | `41, 4, 29, 26, 17` |

**Vector 2**: every selection is drawn, so the result is a full permutation.

| Input | Value |
|---|---|
| Game id | `7c9e6679-7425-40de-944b-e07fc1f90ae7` |
| Seed | `ff` × 32 |
| Beacon randomness | `00` × 32 |
| Selection numbers | 1 to 10 |
| Count | 10 |
| **Commitment** | `7af173b68a9bad753072c5cba536f3f5409307a64333bd5329a03ac0e537a2bd` |
| **Winning numbers** (draw order) | `7, 3, 9, 4, 8, 10, 6, 1, 5, 2` |

**Vector 3**: as vector 2, but with non-contiguous selection numbers (e.g. after some were disabled).

| Input | Value |
|---|---|
| Selection numbers | `3, 7, 11, 19, 23, 42` |
| Count | 3 |
| **Winning numbers** (draw order) | `3, 7, 23` |

These vectors do not exercise the rejection in `uniform`, which is very rare for realistic selection
counts. Implementations should test it separately, by supplying a word at or above `limit` and checking
that it is discarded.

## Exclusions

- **Games without a draw record** were created before provably fair draws were introduced. They are
  drawn with a cryptographically secure random number generator, but cannot be verified.
- **Manually resulted games** (result mode `Manual`) have their winning numbers supplied by an
  administrator. This is only possible when manual resulting is enabled, which is intended for local
  development and testing only. Their results are labelled as manual, and their seed is never revealed, so
  they can't be verified.

## Operator commitments

Every game that players can enter is drawn, using its committed inputs, and is never re-drawn. The only
exceptions are listed below. They are fixed in advance, can be checked by anyone, and never depend on the
result or on the entries.

### Cancelling and voiding

What may stop a game depends on how far it has progressed. The later a game is stopped, the more it
affects players, and once the round is published, the operator could know the result.

| Game state | Allowed | Why |
|---|---|---|
| **Future** (entries not yet possible) | Cancelled for any reason. | Nobody has entered, and the result can't be known. |
| **Open or closed** (entries possible, round not yet published) | Voided only if its inputs fail the checks at opening or closing (see [Lifecycle](#game-opens-and-closes)). | The result can't be known, but players have entered expecting a draw. |
| **After the draw time** (round published, or due to be) | Voided only if the round can't be fetched and verified within 7 days, or the seed fails its check at draw time. | The operator could know the result, so only reasons outside the operator's control, or that anyone can check, are allowed. |

A game is never cancelled or voided:

- at the operator's discretion once entries are possible;
- because of its entries (for example, because many players chose the same numbers and the potential
  payout is high). This can't change anyone's chance of winning, but would serve the operator at players'
  expense;
- to draw it again.

### When a game is voided

- The game is marked as voided, with the time and the reason, which are published with the game.
- No prizes are assigned, and the game is never drawn. Players are notified (and, where entries are paid
  for, refunded).
- **The seed is still revealed**, if it can be decrypted. If the round was published, anyone can then
  calculate what the result would have been, and confirm that the game wasn't voided to discard it.

## Versioning

Each version is identified by a number, stored with every draw and published. Versions are never changed
or removed, so that every past draw remains verifiable. Any change to this specification that would
change a commitment, a round, or a result (including the beacon network, encodings, or the draw steps)
requires a new version, documented as a new section of this document.
