import { describe, expect, it } from "vitest";
import { Account, AccountGroup } from "../types/account";
import { accountLabel, groupAccountsByRubro } from "./group-accounts";

const account = (id: string, name: string, groupId: string, groupName: string, nature = "Expense", balance = 0): Account => ({
  id, name, groupId, groupName, nature, balance, archived: false, expectedDay: null,
});

describe("groupAccountsByRubro", () => {
  it("groups accounts under their rubro, adding up balances", () => {
    const result = groupAccountsByRubro([
      account("1", "Verdulería", "g1", "Alimentos", "Expense", 30),
      account("2", "Carnicería", "g1", "Alimentos", "Expense", 120),
      account("3", "Caja", "g2", "Caja", "Asset", 500),
    ]);

    expect(result.map((r) => r.name)).toEqual(["Caja", "Alimentos"]);
    expect(result[1].balance).toBe(150);
    expect(result[1].accounts.map((a) => a.name)).toEqual(["Carnicería", "Verdulería"]);
  });

  it("lists every given rubro, empty ones too, with the rubro's own balance", () => {
    const groups: AccountGroup[] = [
      { id: "g1", name: "Alimentos", nature: "Expense", balance: 150, accountCount: 1, archived: false, isCash: false },
      { id: "g3", name: "Vacío", nature: "Expense", balance: 0, accountCount: 0, archived: false, isCash: false },
    ];

    const result = groupAccountsByRubro([account("1", "Carnicería", "g1", "Alimentos", "Expense", 99)], groups);

    expect(result.map((r) => [r.name, r.accounts.length, r.balance])).toEqual([
      ["Alimentos", 1, 150],
      ["Vacío", 0, 0],
    ]);
  });

  it("orders rubros by nature, then name", () => {
    const result = groupAccountsByRubro([
      account("1", "Sueldo", "g1", "Sueldo", "Income"),
      account("2", "Banco", "g2", "Bancos", "Asset"),
      account("3", "Alquiler", "g3", "Alquiler", "Expense"),
      account("4", "Aguinaldo", "g4", "Aguinaldo", "Income"),
    ]);

    expect(result.map((r) => r.name)).toEqual(["Bancos", "Aguinaldo", "Sueldo", "Alquiler"]);
  });
});

describe("accountLabel", () => {
  it("prefixes the rubro", () => {
    expect(accountLabel({ name: "Carnicería", groupName: "Alimentos" })).toBe("Alimentos › Carnicería");
  });

  it("is just the name when the rubro has the account's name", () => {
    expect(accountLabel({ name: "Caja", groupName: "Caja" })).toBe("Caja");
  });
});
