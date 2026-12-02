import { describe, expect, it } from "vitest";
import { formatEntryDate, toEntryDate } from "./entry-date";

describe("toEntryDate", () => {
  it("stores a calendar date as UTC midnight", () => {
    expect(toEntryDate("2026-11-28")).toBe("2026-11-28T00:00:00.000Z");
  });

  it("produces a timestamp that parses back to the same UTC day", () => {
    const d = new Date(toEntryDate("2026-01-01"));
    expect(d.getUTCFullYear()).toBe(2026);
    expect(d.getUTCMonth()).toBe(0);
    expect(d.getUTCDate()).toBe(1);
  });
});

describe("formatEntryDate", () => {
  it("shows the UTC calendar day in Spanish", () => {
    const label = formatEntryDate("2026-03-05T00:00:00.000Z");
    expect(label).toMatch(/\b5\b/);
    expect(label).toMatch(/mar/);
    expect(label).toContain("2026");
  });

  it("does not shift UTC midnight to the previous day (Argentina is UTC-3)", () => {
    // In Argentine local time this instant is still Dec 31, 2025.
    const label = formatEntryDate("2026-01-01T00:00:00.000Z");
    expect(label).toMatch(/\b1\b/);
    expect(label).toMatch(/ene/);
    expect(label).toContain("2026");
  });
});
