import { BudgetSummaryItem } from "../types/period-summary";

export interface BudgetAccountCard {
  accountId: string;
  accountName: string;
  groupName: string;
  budgetedAmount: number | null;
  actualAmount: number;
  percentage: number | null;
}

// The month by account: budgeted accounts first, by name, then the ones that spent without a
// budget, by spending.
export function budgetAccountCards(items: BudgetSummaryItem[]): BudgetAccountCard[] {
  const cards = items.flatMap((item) =>
    item.accounts.map((a) => ({ ...a, groupName: item.groupName })),
  );
  const budgeted = cards
    .filter((c) => c.budgetedAmount !== null)
    .sort((a, b) => a.accountName.localeCompare(b.accountName, "es"));
  const unbudgeted = cards
    .filter((c) => c.budgetedAmount === null)
    .sort((a, b) => b.actualAmount - a.actualAmount || a.accountName.localeCompare(b.accountName, "es"));
  return [...budgeted, ...unbudgeted];
}
