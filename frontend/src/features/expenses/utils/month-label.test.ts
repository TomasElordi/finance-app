import { describe, expect, it } from "vitest";
import { expensesHref, monthLabel } from "./month-label";

describe("monthLabel", () => {
  it("returns the long Spanish month name by default", () => {
    expect(monthLabel(2026, 1)).toBe("enero");
    expect(monthLabel(2026, 3)).toBe("marzo");
    expect(monthLabel(2026, 12)).toBe("diciembre");
  });

  it("returns a short name without a trailing dot", () => {
    for (let m = 1; m <= 12; m++) {
      const label = monthLabel(2026, m, "short");
      expect(label).not.toContain(".");
      expect(label.length).toBeLessThanOrEqual(4);
    }
    expect(monthLabel(2026, 3, "short")).toBe("mar");
  });
});

describe("expensesHref", () => {
  it("builds a query string with year and month", () => {
    expect(expensesHref(2026, 11)).toBe("?year=2026&month=11");
  });

  it("adds the account when given", () => {
    expect(expensesHref(2026, 1, "abc")).toBe("?year=2026&month=1&account=abc");
  });

  it("omits an empty account", () => {
    expect(expensesHref(2026, 1, "")).toBe("?year=2026&month=1");
  });

  it("encodes the account id", () => {
    expect(expensesHref(2026, 1, "a&b=c")).toBe("?year=2026&month=1&account=a%26b%3Dc");
  });
});
