import { describe, expect, it } from "vitest";
import { accountLines } from "./account-lines";

describe("accountLines", () => {
  it("flattens every account of every rubro, with its rubro's name", () => {
    const lines = accountLines([
      {
        groupId: "g1",
        groupName: "Alimentación",
        amount: 300,
        accounts: [
          { accountId: "a1", accountName: "Carnicería", amount: 200 },
          { accountId: "a2", accountName: "Verdulería", amount: 100 },
        ],
      },
      {
        groupId: "g2",
        groupName: "Transporte",
        amount: 50,
        accounts: [{ accountId: "a3", accountName: "Transporte", amount: 50 }],
      },
    ]);

    expect(lines).toEqual([
      { accountId: "a1", accountName: "Carnicería", groupName: "Alimentación", amount: 200 },
      { accountId: "a2", accountName: "Verdulería", groupName: "Alimentación", amount: 100 },
      { accountId: "a3", accountName: "Transporte", groupName: "Transporte", amount: 50 },
    ]);
  });

  it("returns nothing for a month without expenses", () => {
    expect(accountLines([])).toEqual([]);
  });
});
