import { describe, expect, it } from "vitest";
import { monthLabel } from "./month-label";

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
