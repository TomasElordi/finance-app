import { describe, expect, it } from "vitest";
import { CreateEntrySchema } from "./create-entry-schema";

const line = (over: Record<string, unknown> = {}) => ({ accountId: "a1", amount: "100", type: "Debit", ...over });
const valid = () => ({
  title: "Sueldo",
  date: "2026-11-28",
  entryLines: [line(), line({ accountId: "a2", type: "Credit" })],
});

describe("CreateEntrySchema", () => {
  it("accepts a balanced entry and coerces amounts to numbers", () => {
    const parsed = CreateEntrySchema.parse(valid());
    expect(parsed.entryLines.map((l) => l.amount)).toEqual([100, 100]);
    expect(parsed.description).toBeUndefined();
  });

  it("keeps an optional description", () => {
    expect(CreateEntrySchema.parse({ ...valid(), description: "nov" }).description).toBe("nov");
  });

  it.each([
    ["title", { title: "" }, "El título es requerido"],
    ["date", { date: "" }, "La fecha es requerida"],
  ])("requires a %s", (field, over, message) => {
    const result = CreateEntrySchema.safeParse({ ...valid(), ...over });
    expect(result.success).toBe(false);
    expect(result.error?.flatten().fieldErrors[field as "title" | "date"]).toEqual([message]);
  });

  it("needs at least two lines", () => {
    const result = CreateEntrySchema.safeParse({ ...valid(), entryLines: [line()] });
    expect(result.error?.flatten().fieldErrors.entryLines).toEqual(["Se necesitan al menos 2 líneas"]);
  });

  it.each([
    ["a zero amount", line({ amount: "0" })],
    ["a negative amount", line({ amount: "-5" })],
    ["an empty amount", line({ amount: "" })],
    ["a non-numeric amount", line({ amount: "abc" })],
    ["a missing account", line({ accountId: "" })],
    ["an unknown type", line({ type: "Transfer" })],
  ])("rejects a line with %s", (_label, bad) => {
    const result = CreateEntrySchema.safeParse({ ...valid(), entryLines: [bad, line()] });
    expect(result.success).toBe(false);
  });
});
