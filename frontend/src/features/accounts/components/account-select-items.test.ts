import { describe, expect, it } from "vitest";
import { Account } from "../types/account";
import { selectableAccounts } from "./account-select-items";

const account = (id: string, archived = false): Account => ({
  id, name: `Cuenta ${id}`, groupId: "g1", groupName: "Rubro", nature: "Expense", balance: 0, archived, expectedDay: null,
});

describe("selectableAccounts", () => {
  const accounts = [account("1"), account("2", true), account("3")];

  it("leaves archived accounts out", () => {
    expect(selectableAccounts(accounts).map((a) => a.id)).toEqual(["1", "3"]);
  });

  it("keeps the archived account already selected, so an edit form isn't empty", () => {
    expect(selectableAccounts(accounts, "2").map((a) => a.id)).toEqual(["1", "2", "3"]);
  });

  it("ignores a selection that isn't archived or doesn't exist", () => {
    expect(selectableAccounts(accounts, "1").map((a) => a.id)).toEqual(["1", "3"]);
    expect(selectableAccounts(accounts, "9").map((a) => a.id)).toEqual(["1", "3"]);
  });
});
