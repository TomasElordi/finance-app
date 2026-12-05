import { describe, expect, it } from "vitest";
import { expensesHref, parseExpensesFilter } from "./expenses-filter";

const ID = "3f2b8c1e-6d4a-4f7b-9c2e-1a5d8e7f6b40";

describe("expensesHref", () => {
  it("builds a query string with year and month", () => {
    expect(expensesHref(2026, 11)).toBe("?year=2026&month=11");
  });

  it("adds the rubro when given", () => {
    expect(expensesHref(2026, 1, { view: "rubro", id: "abc" })).toBe("?year=2026&month=1&rubro=abc");
  });

  it("omits an empty rubro", () => {
    expect(expensesHref(2026, 1, { view: "rubro", id: "" })).toBe("?year=2026&month=1");
  });

  it("encodes the id", () => {
    expect(expensesHref(2026, 1, { view: "rubro", id: "a&b=c" })).toBe("?year=2026&month=1&rubro=a%26b%3Dc");
    expect(expensesHref(2026, 1, { view: "cuenta", id: "a&b" })).toBe(
      "?year=2026&month=1&vista=cuenta&cuenta=a%26b",
    );
  });

  it("keeps the account view with or without a selected account", () => {
    expect(expensesHref(2026, 1, { view: "cuenta" })).toBe("?year=2026&month=1&vista=cuenta");
    expect(expensesHref(2026, 1, { view: "cuenta", id: "abc" })).toBe(
      "?year=2026&month=1&vista=cuenta&cuenta=abc",
    );
  });
});

describe("parseExpensesFilter", () => {
  it("defaults to the rubro view", () => {
    expect(parseExpensesFilter({})).toEqual({ view: "rubro", id: undefined });
  });

  it("reads the selected rubro", () => {
    expect(parseExpensesFilter({ rubro: ID })).toEqual({ view: "rubro", id: ID });
  });

  it("reads the account view and the selected account", () => {
    expect(parseExpensesFilter({ vista: "cuenta" })).toEqual({ view: "cuenta", id: undefined });
    expect(parseExpensesFilter({ vista: "cuenta", cuenta: ID })).toEqual({ view: "cuenta", id: ID });
  });

  it("treats a selected account as the account view, ignoring a rubro", () => {
    expect(parseExpensesFilter({ cuenta: ID, rubro: ID })).toEqual({ view: "cuenta", id: ID });
  });

  it("drops ids that aren't UUIDs", () => {
    expect(parseExpensesFilter({ rubro: "abc" })).toEqual({ view: "rubro", id: undefined });
    expect(parseExpensesFilter({ vista: "cuenta", cuenta: "../x" })).toEqual({ view: "cuenta", id: undefined });
  });

  it("ignores an unknown view", () => {
    expect(parseExpensesFilter({ vista: "otra", rubro: ID })).toEqual({ view: "rubro", id: ID });
  });
});
