// Runs the verification steps of docs/provably-fair.md ("Verification") in the browser.

import { DrandRound, FetchDrandRound } from "./drand";
import {
  algorithmVersionV1,
  beaconRoundV1,
  bytesToHex,
  commitmentV1,
  drawV1,
  hexToBytes,
  roundPublishTimeV1,
  sha256,
} from "./drawV1";

export type CheckStatus = "passed" | "failed" | "unavailable";

export type CheckId =
  "commitment" | "beacon" | "randomness" | "round" | "numbers";

export interface VerificationCheck {
  id: CheckId;
  title: string;
  status: CheckStatus;
  detail: string;
}

export interface VerificationInput {
  gameId: string;
  drawTime: Date;
  /** The game's enabled selection numbers. */
  selectionNumbers: ReadonlyArray<number>;
  /** The game's enabled prizes; the top prize's match count is how many numbers are drawn. */
  prizes: ReadonlyArray<{ position: number; numberMatchCount: number }>;
  algorithmVersion: number;
  commitment: string;
  beaconRound: string;
  revealedSeed?: string | null;
  beaconRandomness?: string | null;
  beaconSignature?: string | null;
  /** The published winning numbers, in draw order. Empty if the game wasn't drawn. */
  winningNumbers: ReadonlyArray<number>;
}

export interface VerificationReport {
  checks: Array<VerificationCheck>;
  /** The numbers recalculated from the revealed seed and the round, when both are available. */
  recalculatedNumbers?: Array<number>;
  /** The round as fetched from drand, if it could be. */
  fetchedRound?: DrandRound;
  fetchError?: string;
}

export interface VerifyOptions {
  fetchRound: FetchDrandRound;
  now?: Date;
}

const titles: Record<CheckId, string> = {
  commitment: "The seed matches the commitment",
  beacon: "The round matches drand",
  randomness: "The randomness matches the signature",
  round: "The round was fixed by the draw time",
  numbers: "The winning numbers were drawn correctly",
};

const seedLength = 32;

function check(
  id: CheckId,
  status: CheckStatus,
  detail: string,
): VerificationCheck {
  return { id, title: titles[id], status, detail };
}

function sameNumbers(a: ReadonlyArray<number>, b: ReadonlyArray<number>) {
  return a.length === b.length && a.every((n, i) => n === b[i]);
}

function decodeSeed(hex: string | null | undefined) {
  if (!hex) return undefined;
  try {
    const seed = hexToBytes(hex);
    return seed.length === seedLength ? seed : null;
  } catch {
    return null;
  }
}

export async function verifyGame(
  input: VerificationInput,
  { fetchRound, now = new Date() }: VerifyOptions,
): Promise<VerificationReport> {
  if (input.algorithmVersion !== algorithmVersionV1) {
    const detail = `This page can't verify algorithm version ${input.algorithmVersion}.`;
    return {
      checks: (Object.keys(titles) as Array<CheckId>).map((id) =>
        check(id, "unavailable", detail),
      ),
    };
  }

  const report: VerificationReport = { checks: [] };
  const round = Number(input.beaconRound);
  const published =
    input.beaconRandomness && input.beaconSignature
      ? {
          randomness: input.beaconRandomness.toLowerCase(),
          signature: input.beaconSignature.toLowerCase(),
        }
      : undefined;

  // 1. The seed was committed to before entries.
  const seed = decodeSeed(input.revealedSeed);
  if (seed === undefined) {
    report.checks.push(
      check(
        "commitment",
        "unavailable",
        "The seed is revealed after the draw.",
      ),
    );
  } else if (seed === null) {
    report.checks.push(
      check(
        "commitment",
        "failed",
        `The revealed seed isn't ${seedLength} bytes of hex.`,
      ),
    );
  } else {
    const commitment = await commitmentV1(input.gameId, seed);
    report.checks.push(
      commitment === input.commitment.toLowerCase()
        ? check(
            "commitment",
            "passed",
            "SHA-256(game id ‖ seed) equals the published commitment.",
          )
        : check(
            "commitment",
            "failed",
            `SHA-256(game id ‖ seed) is ${commitment}, not the published commitment.`,
          ),
    );
  }

  // 2. The beacon value is genuine: fetched independently, it matches the published values.
  const publishTime = roundPublishTimeV1(round);
  if (!Number.isSafeInteger(round) || round < 1) {
    report.checks.push(
      check("beacon", "failed", `"${input.beaconRound}" isn't a valid round.`),
    );
  } else if (publishTime > now) {
    report.checks.push(
      check(
        "beacon",
        "unavailable",
        `Round ${round} hasn't been published yet.`,
      ),
    );
  } else {
    try {
      report.fetchedRound = await fetchRound(round);
    } catch (error) {
      report.fetchError =
        error instanceof Error ? error.message : "Request failed";
    }
    const fetched = report.fetchedRound;
    if (!fetched) {
      report.checks.push(
        check(
          "beacon",
          "unavailable",
          `Couldn't fetch round ${round} from drand: ${report.fetchError}`,
        ),
      );
    } else if (!published) {
      report.checks.push(
        check(
          "beacon",
          "unavailable",
          `The game wasn't drawn, so no round was published with it. Round ${round} was fetched from ${fetched.endpoint}.`,
        ),
      );
    } else if (
      fetched.randomness === published.randomness &&
      fetched.signature === published.signature
    ) {
      report.checks.push(
        check(
          "beacon",
          "passed",
          `Round ${round} fetched from ${fetched.endpoint} matches the published randomness and signature.`,
        ),
      );
    } else {
      report.checks.push(
        check(
          "beacon",
          "failed",
          `Round ${round} fetched from ${fetched.endpoint} doesn't match the published values.`,
        ),
      );
    }
  }

  // The published values if the game was drawn; otherwise the fetched round, to show what the result
  // would have been (for example, for a voided game whose seed was revealed).
  const beacon = published ?? report.fetchedRound;

  // 3. The randomness matches the signature.
  if (!beacon) {
    report.checks.push(
      check(
        "randomness",
        "unavailable",
        "The round's values are published after the draw.",
      ),
    );
  } else {
    let expected: string | undefined;
    try {
      expected = bytesToHex(await sha256(hexToBytes(beacon.signature)));
    } catch {
      // Not hex: fails below.
    }
    report.checks.push(
      expected === beacon.randomness
        ? check(
            "randomness",
            "passed",
            "The randomness is SHA-256 of the signature.",
          )
        : check(
            "randomness",
            "failed",
            "The randomness isn't SHA-256 of the signature.",
          ),
    );
  }

  // 4. The round was fixed by the draw time.
  const expectedRound = beaconRoundV1(input.drawTime);
  report.checks.push(
    expectedRound === round
      ? check(
          "round",
          "passed",
          `Round ${round} is the first round published at or after the draw time.`,
        )
      : check(
          "round",
          "failed",
          `The draw time gives round ${expectedRound}, not ${input.beaconRound}.`,
        ),
  );

  // 5. The numbers were drawn correctly.
  const count = input.prizes.find((p) => p.position === 1)?.numberMatchCount;
  const randomness = beacon ? decodeRandomness(beacon.randomness) : undefined;
  if (!seed || !randomness) {
    report.checks.push(
      check(
        "numbers",
        "unavailable",
        "Needs the revealed seed and the round's randomness.",
      ),
    );
  } else if (count === undefined || count > input.selectionNumbers.length) {
    report.checks.push(
      check(
        "numbers",
        "failed",
        "The game's prizes and selection numbers can't be drawn.",
      ),
    );
  } else {
    report.recalculatedNumbers = await drawV1(
      input.gameId,
      seed,
      randomness,
      input.selectionNumbers,
      count,
    );
    if (!published || input.winningNumbers.length === 0) {
      report.checks.push(
        check(
          "numbers",
          "unavailable",
          "The game wasn't drawn, so there are no winning numbers to compare.",
        ),
      );
    } else {
      report.checks.push(
        sameNumbers(report.recalculatedNumbers, input.winningNumbers)
          ? check(
              "numbers",
              "passed",
              "Recalculating the draw gives the published winning numbers, in the same order.",
            )
          : check(
              "numbers",
              "failed",
              `Recalculating the draw gives ${report.recalculatedNumbers.join(", ")}.`,
            ),
      );
    }
  }

  return report;
}

function decodeRandomness(hex: string) {
  try {
    const bytes = hexToBytes(hex);
    return bytes.length === 32 ? bytes : undefined;
  } catch {
    return undefined;
  }
}
