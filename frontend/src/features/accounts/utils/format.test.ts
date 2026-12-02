import { describe, expect, it } from "vitest";
import { formatCurrency } from "./format";

const plain = (s: string) => s.replace(/\s/g, " ");

describe("formatCurrency", () => {
  it("formats pesos with es-AR separators and two decimals", () => {
    expect(plain(formatCurrency(1234.5))).toBe("$ 1.234,50");
    expect(plain(formatCurrency(0))).toBe("$ 0,00");
  });

  it("keeps the sign of negative balances", () => {
    expect(plain(formatCurrency(-99.99))).toBe("-$ 99,99");
  });

  it("formats large amounts with thousands separators", () => {
    expect(plain(formatCurrency(1234567.891))).toBe("$ 1.234.567,89");
  });
});
