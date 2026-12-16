// Version 1 (V1DrandQuicknet) of the provably fair draw, as specified in docs/provably-fair.md.
// This must match the specification (and the server) exactly: it's tested against the spec's test vectors.

type Bytes = Uint8Array<ArrayBuffer>;

/** drand quicknet, pinned by version 1. */
export const quicknet = {
  chainHash: "52db9ba70e0cc0f6eaf7803dd07447a1f5477735fd3f661792ba94600c84e971",
  /** Unix time (seconds) at which round 1 was published. */
  genesisTime: 1692803367,
  /** Seconds between rounds. */
  period: 3,
} as const;

export const algorithmVersionV1 = 1;

const streamLabel = new TextEncoder().encode("lottery-draw-v1");
const hexPattern = /^(?:[0-9a-fA-F]{2})*$/;

export function hexToBytes(hex: string): Bytes {
  if (!hexPattern.test(hex)) {
    throw new Error("Not a valid hex string");
  }
  const bytes = new Uint8Array(hex.length / 2);
  for (let i = 0; i < bytes.length; i++) {
    bytes[i] = parseInt(hex.slice(i * 2, i * 2 + 2), 16);
  }
  return bytes;
}

export function bytesToHex(bytes: Uint8Array): string {
  return Array.from(bytes, (b) => b.toString(16).padStart(2, "0")).join("");
}

/** The game id's lowercase, hyphenated form, as UTF-8 bytes. */
export function gameIdBytes(gameId: string): Bytes {
  return new TextEncoder().encode(gameId.toLowerCase());
}

function concat(...parts: Array<Uint8Array>): Bytes {
  const result = new Uint8Array(parts.reduce((n, p) => n + p.length, 0));
  let offset = 0;
  for (const part of parts) {
    result.set(part, offset);
    offset += part.length;
  }
  return result;
}

function uint32BigEndian(value: number): Bytes {
  const bytes = new Uint8Array(4);
  new DataView(bytes.buffer).setUint32(0, value, false);
  return bytes;
}

export async function sha256(data: Bytes): Promise<Bytes> {
  return new Uint8Array(await crypto.subtle.digest("SHA-256", data));
}

async function hmacSha256(key: Bytes, message: Bytes): Promise<Bytes> {
  const cryptoKey = await crypto.subtle.importKey(
    "raw",
    key,
    { name: "HMAC", hash: "SHA-256" },
    false,
    ["sign"],
  );
  return new Uint8Array(await crypto.subtle.sign("HMAC", cryptoKey, message));
}

/** commitment = hex(SHA-256(gameId ‖ seed)) */
export async function commitmentV1(gameId: string, seed: Bytes) {
  return bytesToHex(await sha256(concat(gameIdBytes(gameId), seed)));
}

/** The first round published at or after the draw time. */
export function beaconRoundV1(drawTime: Date): number {
  // In milliseconds, so the division is exact whenever the draw time falls on a round.
  const sinceGenesisMs = drawTime.getTime() - quicknet.genesisTime * 1000;
  return Math.ceil(sinceGenesisMs / (quicknet.period * 1000)) + 1;
}

export function roundPublishTimeV1(round: number): Date {
  return new Date(
    (quicknet.genesisTime + (round - 1) * quicknet.period) * 1000,
  );
}

export type NextWord = () => Promise<number>;

/**
 * Steps 4 to 6 of the draw: picks `count` numbers from the stream of words. Exported so the rejection in
 * `uniform` can be tested with chosen words.
 */
export async function drawFromWords(
  selectionNumbers: ReadonlyArray<number>,
  count: number,
  nextWord: NextWord,
): Promise<Array<number>> {
  const a = [...selectionNumbers].sort((x, y) => x - y);
  if (count > a.length) {
    throw new Error("Count exceeds the number of selection numbers");
  }

  async function uniform(m: number) {
    const limit = 2 ** 32 - (2 ** 32 % m);
    for (;;) {
      const x = await nextWord();
      if (x < limit) return x % m;
    }
  }

  for (let i = 0; i < count; i++) {
    const j = i + (await uniform(a.length - i));
    [a[i], a[j]] = [a[j], a[i]];
  }
  return a.slice(0, count);
}

/** The winning numbers, in draw order. */
export async function drawV1(
  gameId: string,
  seed: Bytes,
  beaconRandomness: Bytes,
  selectionNumbers: ReadonlyArray<number>,
  count: number,
): Promise<Array<number>> {
  const key = await hmacSha256(
    seed,
    concat(beaconRandomness, gameIdBytes(gameId)),
  );

  let block = 0;
  let words: Array<number> = [];
  async function nextWord() {
    if (words.length === 0) {
      const data = await hmacSha256(
        key,
        concat(streamLabel, uint32BigEndian(block++)),
      );
      const view = new DataView(data.buffer);
      words = Array.from({ length: 8 }, (_, i) => view.getUint32(i * 4, false));
    }
    return words.shift()!;
  }

  return drawFromWords(selectionNumbers, count, nextWord);
}
