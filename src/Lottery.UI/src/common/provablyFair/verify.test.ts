import { describe, expect, it } from "vitest";

import { DrandRound, FetchDrandRound } from "./drand";
import {
  CheckId,
  VerificationInput,
  VerificationReport,
  verifyGame,
} from "./verify";

// Vector 1 from docs/provably-fair.md, with real quicknet round 1000000.
const round1000000 = {
  round: 1000000,
  randomness:
    "b22aad4794f7451896f7a371aa46106fd84d919f3f569acd5b2fddf1d1440af3",
  signature:
    "83ad29e4c409f9470fc2ef02f90214df49e02b441a1a241a82d622d9f608ef98fd8b11a029f1bee9d9e83b45088abe72",
};

const resulted: VerificationInput = {
  gameId: "0f8fad5b-d9cb-469f-a165-70867728950e",
  drawTime: new Date("2023-09-27T08:29:24Z"),
  selectionNumbers: Array.from({ length: 50 }, (_, i) => i + 1),
  prizes: [
    { position: 2, numberMatchCount: 4 },
    { position: 1, numberMatchCount: 5 },
  ],
  algorithmVersion: 1,
  commitment:
    "ee5864f240de352dc198f43372a23bd92efb5621397fb7a1eb566b8a7aaf52ae",
  beaconRound: "1000000",
  revealedSeed:
    "000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f",
  beaconRandomness: round1000000.randomness,
  beaconSignature: round1000000.signature,
  winningNumbers: [41, 4, 29, 26, 17],
};

const now = new Date("2026-12-16T12:00:00Z");

function fetchReturning(round: Omit<DrandRound, "endpoint"> = round1000000) {
  const requested: Array<number> = [];
  const fetchRound: FetchDrandRound = async (r) => {
    requested.push(r);
    return { ...round, endpoint: "https://drand.example" };
  };
  return { fetchRound, requested };
}

const failingFetch: FetchDrandRound = async () => {
  throw new Error("offline");
};

function statuses(report: VerificationReport) {
  return Object.fromEntries(
    report.checks.map((c) => [c.id, c.status]),
  ) as Record<CheckId, string>;
}

describe("verifyGame", () => {
  it("passes every check for a fair draw", async () => {
    const { fetchRound, requested } = fetchReturning();
    const report = await verifyGame(resulted, { fetchRound, now });

    expect(statuses(report)).toEqual({
      commitment: "passed",
      beacon: "passed",
      randomness: "passed",
      round: "passed",
      numbers: "passed",
    });
    expect(report.recalculatedNumbers).toEqual([41, 4, 29, 26, 17]);
    expect(requested).toEqual([1000000]);
  });

  it("fails when the seed doesn't match the commitment", async () => {
    const report = await verifyGame(
      { ...resulted, revealedSeed: "01".repeat(32) },
      { ...fetchReturning(), now },
    );
    expect(statuses(report).commitment).toBe("failed");
  });

  it("fails when the seed isn't 32 bytes", async () => {
    const report = await verifyGame(
      { ...resulted, revealedSeed: "0001" },
      { ...fetchReturning(), now },
    );
    expect(statuses(report).commitment).toBe("failed");
  });

  it("fails when the published numbers differ, or are in another order", async () => {
    for (const winningNumbers of [
      [41, 4, 29, 26, 18],
      [4, 17, 26, 29, 41],
    ]) {
      const report = await verifyGame(
        { ...resulted, winningNumbers },
        { ...fetchReturning(), now },
      );
      expect(statuses(report).numbers).toBe("failed");
    }
  });

  it("fails when drand's round differs from the published one", async () => {
    const report = await verifyGame(resulted, {
      ...fetchReturning({ ...round1000000, signature: "00".repeat(48) }),
      now,
    });
    expect(statuses(report).beacon).toBe("failed");
  });

  it("fails when the randomness isn't SHA-256 of the signature", async () => {
    const tampered = { ...round1000000, randomness: "00".repeat(32) };
    const report = await verifyGame(
      { ...resulted, beaconRandomness: tampered.randomness },
      { ...fetchReturning(tampered), now },
    );
    expect(statuses(report).randomness).toBe("failed");
    expect(statuses(report).numbers).toBe("failed");
  });

  it("fails when the round doesn't follow from the draw time", async () => {
    const report = await verifyGame(
      { ...resulted, drawTime: new Date("2023-09-27T08:29:25Z") },
      { ...fetchReturning(), now },
    );
    expect(statuses(report).round).toBe("failed");
  });

  it("still checks the published values when drand can't be reached", async () => {
    const report = await verifyGame(resulted, {
      fetchRound: failingFetch,
      now,
    });
    expect(statuses(report)).toEqual({
      commitment: "passed",
      beacon: "unavailable",
      randomness: "passed",
      round: "passed",
      numbers: "passed",
    });
    expect(report.fetchError).toBe("offline");
  });

  it("only checks the round before the draw, without fetching it", async () => {
    const { fetchRound, requested } = fetchReturning();
    const report = await verifyGame(
      {
        ...resulted,
        revealedSeed: null,
        beaconRandomness: null,
        beaconSignature: null,
        winningNumbers: [],
      },
      { fetchRound, now: new Date("2023-09-27T08:00:00Z") },
    );
    expect(statuses(report)).toEqual({
      commitment: "unavailable",
      beacon: "unavailable",
      randomness: "unavailable",
      round: "passed",
      numbers: "unavailable",
    });
    expect(requested).toEqual([]);
  });

  it("recalculates what a voided game's result would have been", async () => {
    const report = await verifyGame(
      {
        ...resulted,
        beaconRandomness: null,
        beaconSignature: null,
        winningNumbers: [],
      },
      { ...fetchReturning(), now },
    );
    expect(statuses(report)).toEqual({
      commitment: "passed",
      beacon: "unavailable",
      randomness: "passed",
      round: "passed",
      numbers: "unavailable",
    });
    expect(report.recalculatedNumbers).toEqual([41, 4, 29, 26, 17]);
  });

  it("doesn't verify unknown algorithm versions", async () => {
    const report = await verifyGame(
      { ...resulted, algorithmVersion: 2 },
      { ...fetchReturning(), now },
    );
    expect(report.checks.every((c) => c.status === "unavailable")).toBe(true);
  });
});
