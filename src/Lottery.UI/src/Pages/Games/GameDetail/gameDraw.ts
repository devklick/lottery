import { GetGameResponse } from "./game.schema";

type Game = Pick<
  GetGameResponse,
  | "gameStatus"
  | "provablyFair"
  | "prizes"
  | "results"
  | "selectionsRequiredForEntry"
>;

/**
 * How the game's numbers are (or were) drawn:
 * - `provablyFair`: by the provably fair draw, so it can be verified;
 * - `manual`: resulted manually, so its seed is never revealed and it can't be verified;
 * - `legacy`: created before provably fair draws were introduced, so it can't be verified.
 */
export type DrawKind = "provablyFair" | "manual" | "legacy";

export function getDrawKind(game: Game): DrawKind {
  if (!game.provablyFair) return "legacy";
  // A provably fair draw always reveals the seed when it results the game.
  if (game.gameStatus === "resulted" && !game.provablyFair.revealedSeed)
    return "manual";
  return "provablyFair";
}

/** How many numbers are drawn: the top prize's match count. */
export function getDrawCount(game: Game): number {
  return (
    game.prizes.find((p) => p.position === 1)?.numberMatchCount ??
    game.selectionsRequiredForEntry
  );
}

/**
 * The winning numbers, in draw order when the draw recorded it (provably fair draws), otherwise in
 * ascending order.
 */
export function getWinningNumbers(game: Game): Array<number> {
  const inDrawOrder = game.results.every((r) => r.drawPosition != null);
  return [...game.results]
    .sort((a, b) =>
      inDrawOrder
        ? a.drawPosition! - b.drawPosition!
        : a.selectionNumber - b.selectionNumber,
    )
    .map((r) => r.selectionNumber);
}
