import { describe, expect, it } from "vitest";
import { argentinaToday, argentinaTodayIso } from "./argentina-date";

describe("argentinaToday", () => {
  it.each([
    // 23:59 in Argentina on the last day of November: still November.
    ["2026-11-30T23:59:00-03:00", { year: 2026, month: 11, day: 30 }, "2026-11-30"],
    // 21:00 in Argentina is already December 1st in UTC.
    ["2026-12-01T00:00:00Z", { year: 2026, month: 11, day: 30 }, "2026-11-30"],
    ["2026-11-30T21:00:00-03:00", { year: 2026, month: 11, day: 30 }, "2026-11-30"],
    // 00:00 in Argentina: December.
    ["2026-12-01T00:00:00-03:00", { year: 2026, month: 12, day: 1 }, "2026-12-01"],
    // New Year's Eve: UTC is in 2027, Argentina still in 2026.
    ["2027-01-01T02:59:00Z", { year: 2026, month: 12, day: 31 }, "2026-12-31"],
    ["2027-01-01T03:00:00Z", { year: 2027, month: 1, day: 1 }, "2027-01-01"],
  ])("at %s", (instant, day, iso) => {
    const now = new Date(instant);
    expect(argentinaToday(now)).toEqual(day);
    expect(argentinaTodayIso(now)).toBe(iso);
  });
});
