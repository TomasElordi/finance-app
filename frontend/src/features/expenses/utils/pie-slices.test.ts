import { describe, expect, it } from "vitest";
import { expensePie, formatShare } from "./pie-slices";

function items(...amounts: number[]) {
  return amounts.map((amount, i) => ({ id: `id${i}`, name: `Rubro ${i}`, amount }));
}

describe("expensePie", () => {
  it("returns no slices for a month without expenses", () => {
    expect(expensePie([])).toEqual({ slices: [], colors: {}, hasNegatives: false });
  });

  it("sorts the slices from largest to smallest without changing the input", () => {
    const input = items(10, 30, 20);
    expect(expensePie(input).slices.map((s) => s.id)).toEqual(["id1", "id2", "id0"]);
    expect(input.map((i) => i.amount)).toEqual([10, 30, 20]);
  });

  it("gives five expenses a slice each, without Otros", () => {
    const { slices } = expensePie(items(50, 40, 30, 20, 10));
    expect(slices).toHaveLength(5);
    expect(slices.every((s) => s.id !== undefined)).toBe(true);
    expect(new Set(slices.map((s) => s.color)).size).toBe(5);
  });

  it("groups everything after the fifth in Otros, which has no id", () => {
    const { slices, colors } = expensePie(items(60, 50, 40, 30, 20, 10, 5));
    expect(slices).toHaveLength(6);
    expect(slices[5]).toEqual({ name: "Otros", amount: 15, color: "var(--pie-other)" });
    expect(colors.id5).toBe("var(--pie-other)");
    expect(colors.id6).toBe("var(--pie-other)");
  });

  it("gives each item the color of its slice", () => {
    const { slices, colors } = expensePie(items(10, 30, 20));
    for (const slice of slices) expect(colors[slice.id!]).toBe(slice.color);
  });

  it("leaves out negative and zero amounts, and reports the negatives", () => {
    const pie = expensePie(items(100, -20, 0));
    expect(pie.slices.map((s) => s.id)).toEqual(["id0"]);
    expect(pie.colors).toEqual({ id0: "var(--pie-1)" });
    expect(pie.hasNegatives).toBe(true);
  });

  it("doesn't report negatives for a zero amount", () => {
    expect(expensePie(items(100, 0)).hasNegatives).toBe(false);
  });

  it("returns no slices when every amount is negative", () => {
    expect(expensePie(items(-10, -5)).slices).toEqual([]);
  });
});

describe("formatShare", () => {
  it.each([
    [25, 100, "25%"],
    [1, 3, "33%"],
    [-20, 80, "-25%"],
    [120, 100, "120%"],
    [10, 0, "0%"],
    [10, -5, "0%"],
  ])("%d of %d is %s", (amount, total, expected) => {
    expect(formatShare(amount, total)).toBe(expected);
  });
});
