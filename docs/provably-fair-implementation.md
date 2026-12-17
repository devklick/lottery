# Provably fair draws: implementation plan

The steps to implement [provably-fair.md](provably-fair.md), in order. The specification is the source of
truth; where this plan and the specification disagree, the specification wins.

Each phase can be merged on its own. Until phase 7, games are still drawn the existing (legacy) way, and
games without a `GameDraw` continue to be drawn that way afterwards.

Status: `[x]` done, `[ ]` to do.

## Phase 0: Fix the existing resulting process

Problems in the current resulting process that would get in the way of everything after it.

- [x] `ResultRepository.GamesToResult` excludes games that have already been resulted (`ResultedAt == null`).
- [x] Only enabled selections can be drawn (`GamesToResult` includes enabled selections only).
- [x] Retrying a partially resulted game re-uses its saved results instead of drawing again
  (`GamesToResult` includes results; `GetWinningSelections` matches on `SelectionId`).
- [x] Game status is calculated from the app's `TimeProvider` (`Game.GetGameStatus(utcNow)`), not `DateTime.UtcNow`.
- [x] Integration test infrastructure for `ResultService` (`ResultingTestBase`, `ResultingTestContext`, `GameBuilder`).
- [x] `ResultWorker` doesn't stop when one game fails: log the failure and continue with the next game.
  Each game is resulted in its own scope, so a failure can't affect other games.
  This matters more from phase 7, where "round not yet available" is a normal outcome.
- [x] `CreateGameRequestBody` and `EditGameRequestBody` validate `CloseTime <= DrawTime`.
  The beacon round is derived from the draw time.
- [x] Return an error when a partially resulted game's saved results don't match the number to draw,
  instead of assigning prizes from them.

## Phase 1: Specification

- [x] [provably-fair.md](provably-fair.md): guarantees, encodings, version 1, lifecycle, verification,
  reference implementation and test vectors.
- [x] Decide the voiding policy (see "Operator commitments" in the specification), and update the specification.

## Phase 2: Data model

- [x] `DrawAlgorithmVersion` enum, stored as an integer (`Lottery.DB/Entities/Dbo/DrawAlgorithmVersion.cs`).
- [x] `GameDraw` entity, one per game, and `Game.Draw` navigation (`Lottery.DB/Entities/Dbo/GameDraw.cs`).
- [x] Migration `AddGameDraw`.
- [x] `GameDrawSecret` entity holding the encrypted seed, in its own table so its permissions can be tighter
  (`Lottery.DB/Entities/Dbo/GameDrawSecret.cs`), and `GameDraw.Secret` navigation (foreign key to `game_draw.game_id`). Migration `SplitGameDrawSecret`.
- [x] Database permissions (`Lottery.DB.Bootstrap/Seeding/DatabaseUsers.cs`), checked against a database
  created by the bootstrapper:
  - Table grants are re-applied on every bootstrap run, so tables added by later migrations (such as
    `game_draw`) are accessible on existing databases.
  - `game_draw_secret`: the API can insert, update the seed, delete, and read `game_id` only (it can't read the
    seed); the resulting service can read and delete only.

## Phase 3: Seed encryption

Public-key encryption: the API encrypts the seed with a **public key**, and only the resulting service holds the
**private key** to decrypt it. A compromised API (even with database access) can't decrypt any seed, and
nothing secret is stored in the database. ASP.NET Core Data Protection was ruled out: on Linux it stores its keys
unencrypted, in the same database as the seeds.

- [x] Choose the approach: public-key encryption.
- [x] Algorithm: **RSA-OAEP with SHA-256**, 3072-bit key or larger (`RSA.Encrypt` with
  `RSAEncryptionPadding.OaepSHA256`; a 32-byte seed fits in one block). Ciphertext is 384 bytes for a 3072-bit key.
- [x] Keys, as PEM files, mounted as Docker secrets (not environment variables, which `docker inspect` shows):
  - `LOTTERY_SEED_PUBLIC_KEY_PATH` / `LOTTERY_SEED_PRIVATE_KEY_PATH` in `.env`: the host paths.
  - The API gets only the public key (`SeedEncryption__PublicKeyPath`), the resulting service only the private key
    (`SeedEncryption__PrivateKeyPath`), at `/run/secrets/...`.
  - Generate with `openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:3072 -out seed-private.pem` and
    `openssl pkey -in seed-private.pem -pubout -out seed-public.pem`.
- [x] `SeedEncryptorOptions` / `SeedDecryptorOptions`, validated at startup.
- [x] `SeedEncryptor` (API) and `SeedDecryptor` (resulting service) in `Lottery.Resulting/ProvablyFair/Encryption`,
  registered with `AddSeedEncryptor` / `AddSeedDecryptor`. The key is loaded and checked at startup (size; public
  only for the encryptor, private for the decryptor), and its `KeyId` logged.
- [x] Local development (outside Docker): user secrets, each service with only its own key:
  `dotnet user-secrets set SeedEncryption:PublicKeyPath <path> --project src/Lottery.Api` and
  `dotnet user-secrets set SeedEncryption:PrivateKeyPath <path> --project src/Lottery.ResultService`.
- [x] Key identifier, so keys can be rotated: `GameDrawSecret.KeyId`, the SHA-256 fingerprint of the public key
  (lowercase hex) used for the seed. Migration `AddGameDrawSecretKeyId`. The API can update `key_id` along with
  `encrypted_seed`, but can't read it.
- [x] Retired keys: `SeedDecryptor` holds the current private key and any retired ones
  (`SeedEncryption:RetiredPrivateKeyPaths`), and decrypts each seed with the key its `KeyId` names. An unknown
  `KeyId` is an error, never a fallback to another key.
- [x] Unit tests (`test/Lottery.Resulting.Test`): a round trip succeeds; encryption is randomised; tampered
  ciphertext, the wrong private key and an unknown `KeyId` fail; failures don't include the seed or ciphertext;
  `KeyId` matches the `openssl` fingerprint; key checks; and the registration fails at startup for a missing,
  invalid, wrong-type or too-small key.
- [x] Integration tests: `TestSeedKeys` (`Lottery.Test.Common`) generates a key pair per test run; the test factory
  gives the API the public key.

**Rotating the key pair:**

1. Generate a new key pair, and back up the new private key.
2. Resulting service: make the new private key `PrivateKeyPath`, and add the old one to `RetiredPrivateKeyPaths`
   (in Docker, as another secret: `SeedEncryption__RetiredPrivateKeyPaths__0: /run/secrets/...`). Restart it.
3. API: switch `PublicKeyPath` to the new public key, and restart it. Check the logged key ids match the resulting
   service's current key.
4. Once every game whose secret has the old `KeyId` has been resulted (or voided), remove the old key from
   `RetiredPrivateKeyPaths`. Its seeds have all been revealed by then, so the old key is no longer needed.

The API can't check its own encryption (it has no private key), so a wrong public key is only found by the resulting
service. The integrity check when a game opens (phase 7, voiding) catches this before entries close, and both
services log the key id at startup, so a mismatch is easy to spot.

## Phase 4: Commitment and draw algorithm

Pure code with no I/O, implementing the specification exactly.

- [x] Version definitions: `DrawAlgorithms`, `DrawAlgorithmDefinition`, `RandomnessBeacon` and
  `DrandBeacon`, with quicknet's fixed parameters and round calculation (`Lottery.Resulting/ProvablyFair`).
- [x] `ProvablyFairDraw` in `Lottery.Resulting/ProvablyFair`: static and pure (the randomness comes from its inputs).
  - `Commit(Guid gameId, seed)`.
  - `Draw(Guid gameId, seed, beaconRandomness, selectionNumbers, count)`, with the internal `WordStream` and
    `Uniform` (visible to the test project, so the rejection can be tested). Clears the derived key after use.
- [x] `ISeedGenerator` / `RandomSeedGenerator` (`ProvablyFair/Seeding`), registered in the API with
  `AddSeedGenerator()`; an interface so tests can supply a known seed.
- [x] Unit tests (`test/Lottery.Resulting.Test`, `ProvablyFairDrawTest`):
  - The specification's test vectors (commitments and draws), and the word stream against the Python reference.
  - Rejection sampling: words at or above `limit` are discarded; `uniform(1)` still uses a word.
  - Every number is drawn with roughly equal frequency, in every draw position.
  - No duplicates; result length is `count`; `count == n` works; `count > n`, a negative count, duplicate
    numbers and wrong-length seeds or beacon values fail; the input order doesn't matter.
- [x] `DrandBeacon.GetRoundAt` / `GetRoundTime` against the specification's examples, and quicknet's pinned
  parameters against the specification (`DrandBeaconTest`).
- [x] Legacy draws (games without a `GameDraw`): fix `Rng.TakeRandom` (its upper bound excludes the last
  item: use `Next(0, set.Count)`), and use `RandomNumberGenerator.GetInt32` instead of `Random.Shared`.
  Remove the TODO in `Rng.cs`.

## Phase 5: Beacon client

- [x] `IBeaconClient<TBeacon>` in `Lottery.Resulting/ProvablyFair/Beacon`, with `DrandBeaconClient` using a typed
  `HttpClient` (`AddBeaconClients`, 10 second timeout) and the endpoints from the version's `DrandBeacon`:
  - `GetRoundAsync(beacon, round)` returns the verified round, "not yet available" (a normal outcome, not an
    error), or a failure with a reason. Only cancellation throws.
  - Not yet available: before the round's publish time (no request is made), on 425, or on 404 within
    `GracePeriodSeconds` of the publish time.
  - Fall back to the next endpoint when one fails, times out or returns invalid data.
- [x] Verify each round before use:
  - The response is for the requested round.
  - `randomness = SHA-256(signature)` is always computed; if the response includes `randomness`, it must match.
  - **To start:** fetch the round from two endpoints and require them to match. If any two disagree, fail.
  - [ ] **Later:** verify the BLS signature against the pinned public key with a BLS library, removing the
    need to trust the endpoints.
- [x] Tests with a stubbed `HttpMessageHandler`: available, not yet available, endpoints disagree,
  randomness doesn't match signature, endpoint failure with fallback. Use the specification's
  round `1000000` as real data.

## Phase 6: Game creation and editing (API)

- [x] `GameService.CreateGame`: create the seed, commitment, encrypted seed and round (from the draw time,
  using `DrawAlgorithms.Current`), and add the `GameDraw` and `GameDrawSecret` with the game.
  Done by `GameDrawFactory` (in `Lottery.Resulting`), which wipes the seed after use.
- [x] The API must never load a `GameDrawSecret` (it can't read the seed, so the query fails): don't include
  `GameDraw.Secret`, and change secrets only by inserting, or with `ExecuteUpdate` / `ExecuteDelete`.
- [x] `GameService.EditGame`: when the draw time changes (only possible while the game is in the future),
  recalculate the round. The seed and commitment don't change.
- [x] Repositories: include `Draw` (never `Secret`) in `GameRepository.GetGame`. Not needed in `SearchGames`,
  as the UI only shows it on the game page.
- [x] Responses: a `ProvablyFair` section on `GetGameResponse` (in `GameMappings`), null for legacy games:
  - Always: algorithm version (as the published number), commitment, round, and when the round is published
    (derived from the round, as UTC).
  - Once resulted: revealed seed, beacon randomness, beacon signature.
  - Never: the encrypted seed or key id. Tested against the create, get, edit and search responses.
- [x] Integration tests: creating a game creates a draw with a commitment and the expected round;
  editing the draw time updates the round but not the commitment.

## Phase 7: Resulting

- [x] `ResultRepository.GamesToResult` includes `Draw` and `Draw.Secret`.
- [x] `ProvablyFairDrawer` (no database access): checks the configuration, fetches and verifies the round,
  decrypts the seed and checks it against the commitment, draws, and returns the numbers and the reveal, or why
  it couldn't (`DrawOutcome`: not ready, beacon failed, integrity failed). Wipes the seed after use.
- [x] `ResultService.ResultGame(game, DrawOutcome.Drawn)` saves a drawn game: results, prizes, the reveal and
  `ResultedAt`, and deletes the `GameDrawSecret`, in one transaction (as does the existing
  `ResultGame(game, numbers)`). Saved results are re-used only if they match the draw. `ResultGame(game, [])`
  refuses games with a draw, so they're never drawn with the legacy `Rng`.
- [x] `GameResult.DrawPosition` (1 to n) records the draw order of a provably fair draw (null for legacy and
  manual results); `GetGameResponse` returns results in draw order, with their positions.
- [x] `AutomatedResultService` (registered only in the result service): draws games with a `GameDraw` with
  `ProvablyFairDrawer` and saves them with `ResultGame(game, drawn)`, and legacy games with the `Rng`. Returns an
  `AutomatedResult`: resulted, no longer ready, not ready, failed (retryable), or integrity failed (never resulted).
- [x] `ResultService.ResultGame`, with no manual numbers:
  - **No `GameDraw` (legacy):** draw with the fixed `Rng`, as now.
  - **With a `GameDraw`:**
    1. Fetch and verify the round (phase 5). If it isn't available yet, return a "not ready" result;
       the worker skips the game and tries again on its next iteration.
    2. Decrypt the seed and check it against the commitment. On a mismatch, stop and report an error;
       never result the game.
    3. Draw with `ProvablyFairDraw.Draw`, using the game's enabled selection numbers and the top prize's match count.
    4. In one transaction: save the results, the revealed seed, beacon randomness and signature,
       the entry prizes, and `ResultedAt`, and delete the `GameDrawSecret` (the seed is now public).
  - **Retry of a partially resulted game:** re-use the saved results (as now), and still save the reveal.
- [x] Manual numbers (only when `AllowManualResulting` is enabled, through the API): result mode `Manual`.
  The seed is never revealed, as the API can't decrypt it: the draw keeps its secret, and shows no reveal.
  The shared resulting core must therefore not require a reveal, or touch `GameDrawSecret`, for manual results.
- [x] `ResultWorker`: uses `AutomatedResultService`; treats "not ready" as normal (debug log), logs failures without
  stopping, and integrity failures as critical (until voiding handles them, they're logged every iteration).
- [x] Voiding (see "Operator commitments" in the specification):
  - [x] `Game.VoidedAt` and `Game.VoidReason` (`GameVoidReason`, stored as an integer), with a `Voided` game
    status; voided games are never resulted, entered, edited or checked, and get no prizes. Published by
    `GetGame` (the reason by name) and searchable by status.
  - [x] Integrity checks when the game opens and when it closes, run by the result worker before resulting
    (`GameDraw.OpenCheckedAt` / `CloseCheckedAt` record them): the seed decrypts and matches the commitment,
    and the configuration can be drawn. A failure voids the game (`InputsCheckFailed`).
  - [x] Void the game if the round isn't available and verified within 7 days of the draw time
    (`BeaconUnavailable`), or the inputs fail their check at draw time (`DrawCheckFailed`).
  - [x] Reveal the seed when voiding, if it can be decrypted (and delete the encrypted copy).
  - [ ] Notify players. There's no notification mechanism yet: for now, the game's status shows it's voided.
- [x] Draw inputs and entries fixed: prizes can only change while the game is in the future (like its times and
  selections), and entries can't be changed once the game closes.
- [x] Integration tests (with a stubbed beacon client and the fake time provider):
  - Before the round is available, the game isn't resulted; after, it is.
  - The results match the specification's algorithm for the stored inputs.
  - The revealed seed matches the commitment.
  - A commitment mismatch stops resulting.
  - Legacy games are still resulted.
  - Each voiding reason voids the game, reveals the seed, and assigns no prizes.

## Phase 8: Verification for players

- [x] UI, open games: show the commitment, round, and when the round will be published
  ("Result will be derived from drand quicknet round N").
- [x] UI, resulted games: show the revealed seed, beacon values and winning numbers, with a
  **Verify this draw** action that re-runs the verification in the browser:
  - Web Crypto for SHA-256 and HMAC-SHA256.
  - Fetch the round directly from a drand endpoint.
  - Check the commitment, randomness and winning numbers.
  - Must reproduce the specification's test vectors (add tests).
- [ ] Publish the specification where players can read it (e.g. a page in the UI linking to it).
  The verify page has a short summary of the draw, but not the full specification.
- [x] Label legacy and manually resulted games as not verifiable.

## Phase 9: Rollout checklist

- [ ] Phase 0 fixes merged and deployed first.
- [ ] The key pair is generated and stored securely (outside the repository); the API has only the public key,
  and the resulting service only the private key. The fingerprints logged at startup match.
- [ ] A backup of the private key exists: without it, unresulted games can't be drawn and are voided.
- [ ] Unit tests, test vectors and browser verification all agree.
- [ ] Integration tests cover create → draw → verify end to end.
- [ ] The seed never appears in logs (check the `LoggerMessage` templates) or API responses.
- [x] The voiding policy is decided and published in the specification.
- [ ] `AllowManualResulting` is `false` in every non-local environment (the default in Docker).
