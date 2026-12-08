import { describe, expect, it } from "vitest";
import { budgetAccountCards } from "./account-cards";
import { BudgetSummaryItem } from "../types/period-summary";

const items: BudgetSummaryItem[] = [
  {
    groupId: "g1",
    groupName: "Alimentación",
    budgetedAmount: 300,
    actualAmount: 380,
    percentage: 126.67,
    accounts: [
      { accountId: "a1", accountName: "Verdulería", budgetedAmount: 100, actualAmount: 120, percentage: 120 },
      { accountId: "a2", accountName: "Carnicería", budgetedAmount: 200, actualAmount: 150, percentage: 75 },
      { accountId: "a3", accountName: "Kiosco", budgetedAmount: null, actualAmount: 10, percentage: null },
    ],
  },
  {
    groupId: "g2",
    groupName: "Salidas",
    budgetedAmount: 50,
    actualAmount: 90,
    percentage: 180,
    accounts: [
      { accountId: "a4", accountName: "Bar", budgetedAmount: 50, actualAmount: 40, percentage: 80 },
      { accountId: "a5", accountName: "Cine", budgetedAmount: null, actualAmount: 50, percentage: null },
    ],
  },
];

describe("budgetAccountCards", () => {
  it("lists budgeted accounts by name, then unbudgeted ones by spending, with their rubro", () => {
    const cards = budgetAccountCards(items);
    expect(cards.map((c) => c.accountName)).toEqual(["Bar", "Carnicería", "Verdulería", "Cine", "Kiosco"]);
    expect(cards[0].groupName).toBe("Salidas");
    expect(cards[3]).toMatchObject({ groupName: "Salidas", budgetedAmount: null, actualAmount: 50 });
  });

  it("is empty without budgeted rubros", () => {
    expect(budgetAccountCards([])).toEqual([]);
  });
});
