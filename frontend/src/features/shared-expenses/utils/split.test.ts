import { afterEach, describe, expect, it, vi } from "vitest";
import {
  SPLIT_MODE_LABELS,
  defaultDateFor,
  detectMode,
  distribute,
  formatShortDate,
  isoDate,
  toCents,
  todayIso,
} from "./split";

const sum = (xs: number[]) => xs.reduce((a, b) => a + b, 0);

describe("SPLIT_MODE_LABELS", () => {
  it("has a label for every split mode", () => {
    expect(SPLIT_MODE_LABELS).toEqual({
      equal: "Partes iguales",
      percent: "Porcentaje",
      amount: "Montos exactos",
    });
  });
});

describe("toCents", () => {
  it("converts numbers to integer cents", () => {
    expect(toCents(12.34)).toBe(1234);
    expect(toCents(0)).toBe(0);
  });

  it("rounds away floating point noise", () => {
    expect(toCents(19.99)).toBe(1999);
    expect(toCents(0.1 + 0.2)).toBe(30);
  });

  it("parses strings with a dot or a comma as decimal separator", () => {
    expect(toCents("10.5")).toBe(1050);
    expect(toCents("12,34")).toBe(1234);
  });

  it("keeps negative amounts negative", () => {
    expect(toCents("-5,25")).toBe(-525);
  });

  it("returns NaN for values that aren't numbers", () => {
    expect(toCents("abc")).toBeNaN();
    expect(toCents(NaN)).toBeNaN();
    expect(toCents(Infinity)).toBeNaN();
  });
});

describe("distribute", () => {
  it("splits evenly when the total divides exactly", () => {
    expect(distribute(10000, [1, 1])).toEqual([5000, 5000]);
  });

  it("gives leftover cents to the first participants so parts add up to the total", () => {
    expect(distribute(10000, [1, 1, 1])).toEqual([3334, 3333, 3333]);
    expect(distribute(10001, [1, 1, 1])).toEqual([3334, 3334, 3333]);
  });

  it("splits proportionally to weights", () => {
    expect(distribute(10000, [70, 30])).toEqual([7000, 3000]);
    expect(distribute(1000, [2, 1])).toEqual([667, 333]);
  });

  it("gives the leftover cent to the largest fraction first", () => {
    // raw parts: 33.3, 66.6 -> the second one is closer to the next cent.
    expect(distribute(100, [1, 2])).toEqual([33, 67]);
  });

  it("never gives anything to participants with weight 0", () => {
    expect(distribute(100, [0, 1, 1])).toEqual([0, 50, 50]);
    expect(distribute(1, [1, 0, 1])).toEqual([1, 0, 0]);
    expect(distribute(101, [1, 0, 0, 1])).toEqual([51, 0, 0, 50]);
  });

  it("returns zeros when all weights are zero (or there are none)", () => {
    expect(distribute(500, [0, 0])).toEqual([0, 0]);
    expect(distribute(500, [])).toEqual([]);
  });

  it("returns zeros when the total is zero", () => {
    expect(distribute(0, [1, 2, 3])).toEqual([0, 0, 0]);
  });

  it.each([
    [9999, [1, 1, 1, 1, 1, 1, 1]],
    [12345, [33, 33, 34]],
    [1, [1, 1, 1]],
    [100000, [12.5, 37.5, 50]],
    [777, [3, 0, 5, 2]],
  ])("always adds up exactly to the total (%s split %j)", (total, weights) => {
    const parts = distribute(total, weights);
    expect(sum(parts)).toBe(total);
    parts.forEach((p) => expect(Number.isInteger(p)).toBe(true));
  });
});

describe("detectMode", () => {
  it("detects an equal split, including one that needed a leftover cent", () => {
    expect(detectMode(10000, [5000, 5000])).toEqual({ mode: "equal", percents: [] });
    expect(detectMode(10000, [3334, 3333, 3333])).toEqual({ mode: "equal", percents: [] });
  });

  it("detects an equal split among only the people who pay something", () => {
    expect(detectMode(10000, [5000, 0, 5000])).toEqual({ mode: "equal", percents: [] });
  });

  it("detects a whole-percent split and returns the percents", () => {
    expect(detectMode(10000, [7000, 3000])).toEqual({ mode: "percent", percents: [70, 30] });
    expect(detectMode(12345, distribute(12345, [60, 25, 15]))).toEqual({
      mode: "percent",
      percents: [60, 25, 15],
    });
  });

  it("falls back to exact amounts when no percent reproduces the parts", () => {
    expect(detectMode(10000, [1234, 8766])).toEqual({ mode: "amount", percents: [] });
  });

  it("falls back to amounts when the parts don't add up to the total", () => {
    expect(detectMode(10000, [7000, 2000])).toEqual({ mode: "amount", percents: [] });
  });

  it("treats a zero total with zero parts as an equal split", () => {
    expect(detectMode(0, [0, 0])).toEqual({ mode: "equal", percents: [] });
  });
});

describe("isoDate", () => {
  it("zero-pads month and day", () => {
    expect(isoDate(2026, 3, 5)).toBe("2026-03-05");
    expect(isoDate(2026, 12, 31)).toBe("2026-12-31");
  });
});

describe("todayIso / defaultDateFor", () => {
  afterEach(() => {
    vi.useRealTimers();
  });

  it("returns today's date in Argentina", () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date(2026, 10, 15, 12, 0, 0));
    expect(todayIso()).toBe("2026-11-15");
  });

  it("defaults to today when viewing the current month", () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date(2026, 10, 15, 12, 0, 0));
    expect(defaultDateFor(2026, 11)).toBe("2026-11-15");
  });

  it("defaults to the first day when viewing another month", () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date(2026, 10, 15, 12, 0, 0));
    expect(defaultDateFor(2026, 10)).toBe("2026-10-01");
    expect(defaultDateFor(2025, 11)).toBe("2025-11-01");
  });

  it("uses Argentina's day when UTC is already in the next month", () => {
    // 21:30 in Argentina on November 30th = December 1st in UTC.
    const now = new Date("2026-12-01T00:30:00Z");
    expect(todayIso(now)).toBe("2026-11-30");
    expect(defaultDateFor(2026, 11, now)).toBe("2026-11-30");
    expect(defaultDateFor(2026, 12, now)).toBe("2026-12-01");
  });
});

describe("formatShortDate", () => {
  it("shows dd/mm for an ISO date", () => {
    expect(formatShortDate("2026-11-28")).toBe("28/11");
    expect(formatShortDate("2026-01-05")).toBe("05/01");
  });
});
