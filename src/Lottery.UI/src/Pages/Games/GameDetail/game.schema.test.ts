import { describe, expect, it } from "vitest";

import { getGameResponseSchema } from "./game.schema";

const resultedAtSchema = getGameResponseSchema.shape.resultedAt;

describe("getGameResponseSchema.resultedAt", () => {
  it("keeps null as null", () => {
    expect(resultedAtSchema.parse(null)).toBeNull();
  });

  it("parses a date string", () => {
    expect(resultedAtSchema.parse("2026-12-16T20:00:00Z")).toEqual(
      new Date("2026-12-16T20:00:00Z"),
    );
  });
});
