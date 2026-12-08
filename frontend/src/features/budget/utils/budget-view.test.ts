import { describe, expect, it } from "vitest";
import { budgetHref, parseBudgetView } from "./budget-view";

describe("parseBudgetView", () => {
  it("reads the account view", () => {
    expect(parseBudgetView("cuenta")).toBe("cuenta");
  });

  it("falls back to the rubro view", () => {
    expect(parseBudgetView(undefined)).toBe("rubro");
    expect(parseBudgetView("rubro")).toBe("rubro");
    expect(parseBudgetView("otra")).toBe("rubro");
  });
});

describe("budgetHref", () => {
  it("keeps the period and adds the view only when it isn't the default", () => {
    expect(budgetHref(2026, 12, "rubro")).toBe("?year=2026&month=12");
    expect(budgetHref(2026, 12, "cuenta")).toBe("?year=2026&month=12&vista=cuenta");
  });
});
