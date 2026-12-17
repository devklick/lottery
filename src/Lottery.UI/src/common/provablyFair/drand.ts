import { quicknet } from "./drawV1";

/** Public drand HTTP endpoints. Any endpoint will do: a round is valid wherever it comes from. */
export const drandEndpoints = [
  "https://api.drand.sh",
  "https://api2.drand.sh",
  "https://api3.drand.sh",
  "https://drand.cloudflare.com",
] as const;

export interface DrandRound {
  round: number;
  randomness: string;
  signature: string;
  /** Where the round was fetched from. */
  endpoint: string;
}

export type FetchDrandRound = (round: number) => Promise<DrandRound>;

const hexPattern = /^(?:[0-9a-f]{2})+$/;

function parseRound(
  body: unknown,
  round: number,
  endpoint: string,
): DrandRound {
  const value = body as Partial<Record<string, unknown>> | null;
  const randomness = String(value?.randomness ?? "").toLowerCase();
  const signature = String(value?.signature ?? "").toLowerCase();
  if (
    value?.round !== round ||
    !hexPattern.test(randomness) ||
    !hexPattern.test(signature)
  ) {
    throw new Error(`Unexpected response from ${endpoint}`);
  }
  return { round, randomness, signature, endpoint };
}

/** Fetches a quicknet round from drand's v1 API, trying each endpoint in turn. */
export const fetchDrandRound: FetchDrandRound = async (round) => {
  const errors: Array<string> = [];
  for (const endpoint of drandEndpoints) {
    try {
      const response = await fetch(
        `${endpoint}/${quicknet.chainHash}/public/${round}`,
        { signal: AbortSignal.timeout(10_000) },
      );
      if (!response.ok) {
        errors.push(`${endpoint}: HTTP ${response.status}`);
        continue;
      }
      return parseRound(await response.json(), round, endpoint);
    } catch (error) {
      errors.push(
        `${endpoint}: ${error instanceof Error ? error.message : "request failed"}`,
      );
    }
  }
  throw new Error(`Couldn't fetch round ${round} (${errors.join("; ")})`);
};
