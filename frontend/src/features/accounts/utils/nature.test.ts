import { describe, expect, it } from "vitest";
import { NatureType } from "../types/account";
import { NATURE_OPTIONS, getNatureColor, getNatureLabel, getNatureOrder } from "./nature";

describe("getNatureLabel", () => {
  it.each([
    ["Asset", "Activo"],
    ["Liability", "Pasivo"],
    ["Equity", "Patrimonio Neto"],
    ["Income", "Resultado Positivo"],
    ["Expense", "Resultado Negativo"],
  ])("translates %s to %s", (nature, label) => {
    expect(getNatureLabel(nature)).toBe(label);
  });

  it("returns unknown natures unchanged", () => {
    expect(getNatureLabel("Other")).toBe("Other");
  });
});

describe("getNatureColor", () => {
  it("has a distinct color for every known nature", () => {
    const colors = ["Asset", "Liability", "Equity", "Income", "Expense"].map(getNatureColor);
    expect(new Set(colors).size).toBe(5);
    colors.forEach((c) => expect(c).toMatch(/^bg-\w+-100 /));
  });

  it("falls back to muted colors for unknown natures", () => {
    expect(getNatureColor("Other")).toBe("bg-muted text-muted-foreground");
  });
});

describe("getNatureOrder", () => {
  it("orders natures like a balance sheet", () => {
    const sorted = ["Expense", "Income", "Asset", "Equity", "Liability"].sort(
      (a, b) => getNatureOrder(a) - getNatureOrder(b),
    );
    expect(sorted).toEqual(["Asset", "Liability", "Equity", "Income", "Expense"]);
  });

  it("puts unknown natures last", () => {
    expect(getNatureOrder("Other")).toBe(99);
  });
});

describe("NATURE_OPTIONS", () => {
  it("lists every nature with its numeric value and Spanish label", () => {
    expect(NATURE_OPTIONS).toEqual([
      { value: NatureType.Asset, label: "Activo" },
      { value: NatureType.Liability, label: "Pasivo" },
      { value: NatureType.Equity, label: "Patrimonio Neto" },
      { value: NatureType.Income, label: "Resultado Positivo" },
      { value: NatureType.Expense, label: "Resultado Negativo" },
    ]);
  });
});
