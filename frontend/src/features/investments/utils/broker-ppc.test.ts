import { describe, expect, it } from "vitest";
import { brokerPpcItems } from "./broker-ppc";

const holdings = [
  { id: "a", quantity: 145 },
  { id: "b", quantity: 61 },
];

describe("brokerPpcItems", () => {
  it("sends only the holdings with a PPC, with the app's quantity", () => {
    expect(brokerPpcItems(holdings, { a: "10.51", b: "" })).toEqual({
      items: [{ holdingId: "a", averageCostUsd: 10.51, quantity: 145 }],
    });
  });

  it("accepts a decimal comma", () => {
    expect(brokerPpcItems(holdings, { b: " 7,71 " })).toEqual({
      items: [{ holdingId: "b", averageCostUsd: 7.71, quantity: 61 }],
    });
  });

  it.each(["0", "-1", "abc"])("rejects %s", (value) => {
    expect(brokerPpcItems(holdings, { a: value })).toHaveProperty("error");
  });

  it("asks for at least one PPC", () => {
    expect(brokerPpcItems(holdings, {})).toEqual({ error: "Cargá el PPC de al menos una inversión." });
  });
});
