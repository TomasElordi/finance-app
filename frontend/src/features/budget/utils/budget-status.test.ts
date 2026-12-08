import { describe, expect, it } from "vitest";
import { statusBarColor, statusTextColor } from "./budget-status";

describe("budget status colors", () => {
  it("goes green, yellow from 80% and red from 100%", () => {
    expect(statusBarColor(79.99)).toBe("bg-green-500");
    expect(statusBarColor(80)).toBe("bg-yellow-500");
    expect(statusBarColor(100)).toBe("bg-red-500");
    expect(statusTextColor(50)).toBe("text-green-600");
    expect(statusTextColor(90)).toBe("text-yellow-600");
    expect(statusTextColor(150)).toBe("text-red-600");
  });
});
