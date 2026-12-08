// An account of a budgeted rubro: budgeted ones, and unbudgeted ones that spent in the month.
export interface BudgetAccountLine {
  accountId: string;
  accountName: string;
  // Null when the account has no budget this month: its spending still counts for the rubro.
  budgetedAmount: number | null;
  actualAmount: number;
  percentage: number | null;
}

// A budgeted rubro in a month: its budget (the sum of its accounts'), what its accounts spent,
// and each account.
export interface BudgetSummaryItem {
  groupId: string;
  groupName: string;
  budgetedAmount: number;
  actualAmount: number;
  percentage: number;
  accounts: BudgetAccountLine[];
}
