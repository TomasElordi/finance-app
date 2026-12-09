import { describe, expect, it } from "vitest";
import { CashCushionSchema, CashflowEventSchema, ConfirmEventSchema, ExpectedDaySchema } from "./cashflow-schemas";

const ACCOUNT = "3f2b8c1e-9a4d-4e6f-8b7a-1c2d3e4f5a6b";
const OTHER = "0b0e7c1a-3d4f-4a8e-9b1c-2d3e4f5a6b7c";

const valid = {
  id: "",
  date: "2026-12-18",
  title: " Aguinaldo ",
  amount: "5000.50",
  type: "Inflow",
  accountId: ACCOUNT,
  counterpartAccountId: "",
  repeats: null,
};

describe("CashflowEventSchema", () => {
  it("parses the form, trimming and turning empty ids into null", () => {
    expect(CashflowEventSchema.parse(valid)).toEqual({
      id: null,
      date: "2026-12-18",
      title: "Aguinaldo",
      amount: 5000.5,
      type: "Inflow",
      accountId: ACCOUNT,
      counterpartAccountId: null,
      repeats: false,
    });
  });

  it("reads the repeats checkbox and a counterpart", () => {
    const parsed = CashflowEventSchema.parse({ ...valid, repeats: "on", counterpartAccountId: OTHER });
    expect(parsed.repeats).toBe(true);
    expect(parsed.counterpartAccountId).toBe(OTHER);
  });

  it.each([
    ["empty title", { title: "  " }],
    ["long title", { title: "x".repeat(201) }],
    ["zero amount", { amount: "0" }],
    ["negative amount", { amount: "-1" }],
    ["3 decimals", { amount: "1.001" }],
    ["missing amount", { amount: "" }],
    ["bad type", { type: "Sideways" }],
    ["missing account", { accountId: "" }],
    ["bad date", { date: "18/12/2026" }],
    ["bad counterpart", { counterpartAccountId: "../x" }],
  ])("rejects %s", (_, overrides) => {
    expect(CashflowEventSchema.safeParse({ ...valid, ...overrides }).success).toBe(false);
  });
});

describe("ConfirmEventSchema", () => {
  it("requires the counterpart", () => {
    expect(ConfirmEventSchema.safeParse({ id: ACCOUNT, date: "2026-12-18", counterpartAccountId: "" }).success).toBe(false);
    expect(ConfirmEventSchema.safeParse({ id: ACCOUNT, date: "2026-12-18", counterpartAccountId: OTHER }).success).toBe(true);
  });
});

describe("CashCushionSchema", () => {
  it("turns empty into null and numbers into numbers", () => {
    expect(CashCushionSchema.parse("")).toBeNull();
    expect(CashCushionSchema.parse("100000")).toBe(100000);
  });

  it.each(["-1", "1.001", "abc"])("rejects %s", (value) => {
    expect(CashCushionSchema.safeParse(value).success).toBe(false);
  });
});

describe("ExpectedDaySchema", () => {
  it("accepts 1 to 31 and empty", () => {
    expect(ExpectedDaySchema.parse("1")).toBe(1);
    expect(ExpectedDaySchema.parse("31")).toBe(31);
    expect(ExpectedDaySchema.parse("")).toBeNull();
  });

  it.each(["0", "32", "1.5", "x"])("rejects %s", (value) => {
    expect(ExpectedDaySchema.safeParse(value).success).toBe(false);
  });
});
