import { describe, expect, it } from "vitest";
import { MAX_YEAR, MIN_YEAR, parseMonth, parsePeriod, parseYear } from "./period";

// 15 June 2026, local time.
const now = new Date(2026, 5, 15);

describe("parsePeriod", () => {
  it("reads a valid year and month", () => {
    expect(parsePeriod({ year: "2025", month: "3" }, now)).toEqual({ year: 2025, month: 3 });
  });

  it("uses the current period when the params are missing", () => {
    expect(parsePeriod({}, now)).toEqual({ year: 2026, month: 6 });
  });

  it("accepts the bounds the API accepts", () => {
    expect(parsePeriod({ year: String(MIN_YEAR), month: "1" }, now)).toEqual({ year: MIN_YEAR, month: 1 });
    expect(parsePeriod({ year: String(MAX_YEAR), month: "12" }, now)).toEqual({ year: MAX_YEAR, month: 12 });
  });

  it("falls back for each part on its own", () => {
    expect(parsePeriod({ year: "2025", month: "13" }, now)).toEqual({ year: 2025, month: 6 });
    expect(parsePeriod({ year: "1999", month: "3" }, now)).toEqual({ year: 2026, month: 3 });
  });
});

describe("parseMonth", () => {
  it.each(["0", "13", "-1", "1.5", "12abc", "abc", "", " 3", "0x3", "1e1", "99999999"])(
    "falls back to the current month for %j",
    (value) => {
      expect(parseMonth(value, now)).toBe(6);
    },
  );

  it("accepts a leading zero", () => {
    expect(parseMonth("03", now)).toBe(3);
  });
});

describe("parseYear", () => {
  it.each(["1999", "2101", "0", "9999", "-2026", "2026.5", "20260", "abc", ""])(
    "falls back to the current year for %j",
    (value) => {
      expect(parseYear(value, now)).toBe(2026);
    },
  );
});
