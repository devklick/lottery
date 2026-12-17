import { describe, expect, it } from "vitest";

import {
  beaconRoundV1,
  commitmentV1,
  drawFromWords,
  drawV1,
  hexToBytes,
  roundPublishTimeV1,
} from "./drawV1";

// Test vectors from docs/provably-fair.md.
const vector1 = {
  gameId: "0f8fad5b-d9cb-469f-a165-70867728950e",
  seed: "000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f",
  randomness:
    "b22aad4794f7451896f7a371aa46106fd84d919f3f569acd5b2fddf1d1440af3",
  commitment:
    "ee5864f240de352dc198f43372a23bd92efb5621397fb7a1eb566b8a7aaf52ae",
  winningNumbers: [41, 4, 29, 26, 17],
};
const vector2 = {
  gameId: "7c9e6679-7425-40de-944b-e07fc1f90ae7",
  seed: "ff".repeat(32),
  randomness: "00".repeat(32),
  commitment:
    "7af173b68a9bad753072c5cba536f3f5409307a64333bd5329a03ac0e537a2bd",
};

const range = (from: number, to: number) =>
  Array.from({ length: to - from + 1 }, (_, i) => from + i);

describe("drawV1", () => {
  it("reproduces vector 1", async () => {
    const seed = hexToBytes(vector1.seed);
    expect(await commitmentV1(vector1.gameId, seed)).toBe(vector1.commitment);
    expect(
      await drawV1(
        vector1.gameId,
        seed,
        hexToBytes(vector1.randomness),
        range(1, 50),
        5,
      ),
    ).toEqual(vector1.winningNumbers);
  });

  it("reproduces vector 2", async () => {
    const seed = hexToBytes(vector2.seed);
    expect(await commitmentV1(vector2.gameId, seed)).toBe(vector2.commitment);
    expect(
      await drawV1(
        vector2.gameId,
        seed,
        hexToBytes(vector2.randomness),
        range(1, 10),
        10,
      ),
    ).toEqual([7, 3, 9, 4, 8, 10, 6, 1, 5, 2]);
  });

  it("reproduces vector 3", async () => {
    expect(
      await drawV1(
        vector2.gameId,
        hexToBytes(vector2.seed),
        hexToBytes(vector2.randomness),
        [42, 3, 19, 7, 23, 11], // Order doesn't matter: they're sorted first.
        3,
      ),
    ).toEqual([3, 7, 23]);
  });

  it("treats the game id case-insensitively", async () => {
    const seed = hexToBytes(vector1.seed);
    expect(await commitmentV1(vector1.gameId.toUpperCase(), seed)).toBe(
      vector1.commitment,
    );
  });

  it("refuses to draw more numbers than there are", async () => {
    await expect(
      drawV1(
        vector1.gameId,
        hexToBytes(vector1.seed),
        hexToBytes(vector1.randomness),
        [1, 2],
        3,
      ),
    ).rejects.toThrow();
  });
});

describe("drawFromWords", () => {
  function words(...values: Array<number>) {
    const consumed: Array<number> = [];
    const next = async () => {
      const value = values.shift();
      if (value === undefined) throw new Error("Out of words");
      consumed.push(value);
      return value;
    };
    return { next, consumed };
  }

  it("discards words at or above the limit", async () => {
    // m = 3: limit = 2³² − (2³² mod 3) = 2³² − 1, so 0xffffffff is discarded and 4 gives index 1.
    const stream = words(0xffffffff, 4);
    expect(await drawFromWords([1, 2, 3], 1, stream.next)).toEqual([2]);
    expect(stream.consumed).toEqual([0xffffffff, 4]);
  });

  it("keeps words just below the limit", async () => {
    // 0xfffffffe = 2³² − 2 is below the limit, and 2³² − 2 mod 3 = 2.
    expect(await drawFromWords([1, 2, 3], 1, words(0xfffffffe).next)).toEqual([
      3,
    ]);
  });

  it("consumes a word even when only one number is left", async () => {
    const stream = words(0, 0);
    expect(await drawFromWords([5, 6], 2, stream.next)).toEqual([5, 6]);
    expect(stream.consumed).toHaveLength(2);
  });
});

describe("beaconRoundV1", () => {
  it.each([
    ["2026-12-20T20:00:00Z", 34997812],
    ["2026-12-20T20:00:00.001Z", 34997813],
    ["2026-12-20T20:00:01Z", 34997813],
    ["2026-12-20T20:00:03Z", 34997813],
    ["2023-09-27T08:29:24Z", 1000000],
    ["2023-08-23T15:09:27Z", 1],
  ])("gives the first round at or after %s", (drawTime, round) => {
    expect(beaconRoundV1(new Date(drawTime))).toBe(round);
  });

  it("gives the round's publish time", () => {
    expect(roundPublishTimeV1(1000000).toISOString()).toBe(
      "2023-09-27T08:29:24.000Z",
    );
    expect(roundPublishTimeV1(34997813).toISOString()).toBe(
      "2026-12-20T20:00:03.000Z",
    );
  });
});

describe("hexToBytes", () => {
  it.each(["0", "zz", "0g"])("rejects %s", (hex) => {
    expect(() => hexToBytes(hex)).toThrow();
  });
});
