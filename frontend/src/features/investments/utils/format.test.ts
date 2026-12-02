import { afterEach, describe, expect, it, vi } from "vitest";
import {
  GROUP_COLORS,
  formatChange,
  formatDate,
  formatMoney,
  formatPercent,
  formatQuantity,
  formatShortDate,
  gainClass,
  targetIsOff,
  todayInArgentina,
} from "./format";

// Intl uses non-breaking spaces between the symbol and the number.
const plain = (s: string) => s.replace(/\s/g, " ");

describe("formatMoney", () => {
  it("formats pesos with es-AR separators and two decimals", () => {
    expect(plain(formatMoney(1234.5, "ARS"))).toBe("$ 1.234,50");
  });

  it("formats dollars with the US$ symbol", () => {
    expect(plain(formatMoney(0, "USD"))).toBe("US$ 0,00");
  });

  it("rounds to two decimals and keeps the sign of negative amounts", () => {
    expect(plain(formatMoney(-1234.567, "USD"))).toBe("-US$ 1.234,57");
  });
});

describe("formatPercent", () => {
  it("always shows two decimals with a comma and a trailing %", () => {
    expect(formatPercent(12)).toBe("12,00%");
    expect(formatPercent(3.14159)).toBe("3,14%");
  });

  it("keeps the minus sign for negative values", () => {
    expect(formatPercent(-0.5)).toBe("-0,50%");
  });
});

describe("formatQuantity", () => {
  it("shows up to four decimals and no trailing zeros", () => {
    expect(formatQuantity(1234.56789)).toBe("1.234,5679");
    expect(formatQuantity(10)).toBe("10");
    expect(formatQuantity(0.5)).toBe("0,5");
  });
});

describe("gainClass", () => {
  it("is green for gains above half a cent", () => {
    expect(gainClass(0.01)).toContain("text-green-600");
  });

  it("is destructive for losses below minus half a cent", () => {
    expect(gainClass(-0.01)).toBe("text-destructive");
  });

  it("is neutral for zero and rounding noise", () => {
    expect(gainClass(0)).toBe("");
    expect(gainClass(0.005)).toBe("");
    expect(gainClass(-0.005)).toBe("");
  });
});

describe("GROUP_COLORS", () => {
  it("defines label, row, dot and a hex chart color for every group color", () => {
    const colors = Object.keys(GROUP_COLORS);
    expect(colors).toEqual(["amber", "slate", "green", "red", "blue", "purple", "teal", "pink"]);
    for (const value of Object.values(GROUP_COLORS)) {
      expect(value.label).not.toBe("");
      expect(value.row).toMatch(/^bg-/);
      expect(value.dot).toMatch(/^bg-/);
      expect(value.chart).toMatch(/^#[0-9a-f]{6}$/);
    }
  });
});

describe("targetIsOff", () => {
  it("accepts exactly 100%", () => {
    expect(targetIsOff(100)).toBe(false);
  });

  it("tolerates rounding noise of up to 0.05 points", () => {
    expect(targetIsOff(100.01)).toBe(false);
    expect(targetIsOff(99.95)).toBe(false);
    expect(targetIsOff(100.05)).toBe(false);
  });

  it("flags targets that really don't add up to 100%", () => {
    expect(targetIsOff(100.06)).toBe(true);
    expect(targetIsOff(99.9)).toBe(true);
    expect(targetIsOff(0)).toBe(true);
  });
});

describe("todayInArgentina", () => {
  afterEach(() => {
    vi.useRealTimers();
  });

  it("returns the UTC date when it's already that day in Argentina", () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date("2026-11-28T15:00:00Z"));
    expect(todayInArgentina()).toBe("2026-11-28");
  });

  it("returns the previous day before 03:00 UTC (still the evening in Argentina)", () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date("2026-11-29T02:59:59Z"));
    expect(todayInArgentina()).toBe("2026-11-28");
  });

  it("switches day exactly at 03:00 UTC (midnight in Argentina)", () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date("2026-11-29T03:00:00Z"));
    expect(todayInArgentina()).toBe("2026-11-29");
  });

  it("rolls back across a year boundary", () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date("2027-01-01T01:00:00Z"));
    expect(todayInArgentina()).toBe("2026-12-31");
  });
});

describe("formatDate", () => {
  it("turns an ISO date into dd/mm/yyyy", () => {
    expect(formatDate("2026-11-28")).toBe("28/11/2026");
    expect(formatDate("2026-01-05")).toBe("05/01/2026");
  });
});

describe("formatShortDate", () => {
  it("shows day/month on Argentina's calendar day", () => {
    expect(formatShortDate("2026-11-28T15:00:00Z")).toBe("28/11");
  });

  it("uses the previous day for timestamps before 03:00 UTC", () => {
    expect(formatShortDate("2026-11-29T01:30:00Z")).toBe("28/11");
  });

  it("handles timestamps with an explicit offset", () => {
    expect(formatShortDate("2026-03-01T00:30:00-03:00")).toBe("01/03");
  });
});

describe("formatChange", () => {
  it("prefixes rises with +", () => {
    expect(formatChange(2.345)).toBe("+2,35%");
  });

  it("prefixes falls with a real minus sign (U+2212) and no hyphen", () => {
    expect(formatChange(-1.05)).toBe("−1,05%");
    expect(formatChange(-1.05)).not.toContain("-");
  });

  it("shows no sign for zero or rounding noise", () => {
    expect(formatChange(0)).toBe("0,00%");
    expect(formatChange(0.004)).toBe("0,00%");
    expect(formatChange(-0.004)).toBe("0,00%");
  });
});
