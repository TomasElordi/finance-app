import { describe, expect, it } from "vitest";
import { hasBreakdown } from "./rubro-line";

const line = (groupName: string, ...accounts: string[]) => ({
  groupId: "g",
  groupName,
  amount: 0,
  accounts: accounts.map((accountName, i) => ({ accountId: String(i), accountName, amount: 0 })),
});

describe("hasBreakdown", () => {
  it("is false for a rubro with one account of its own name, or none", () => {
    expect(hasBreakdown(line("Caja", "Caja"))).toBe(false);
    expect(hasBreakdown(line("Resultado del ejercicio (no cerrado)"))).toBe(false);
  });

  it("is true for several accounts or one with another name", () => {
    expect(hasBreakdown(line("Alimentos", "Carnicería", "Verdulería"))).toBe(true);
    expect(hasBreakdown(line("Alimentos", "Carnicería"))).toBe(true);
  });
});
