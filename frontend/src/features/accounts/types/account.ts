export enum NatureType {
  Asset = 0,
  Liability = 1,
  Equity = 2,
  Income = 3,
  Expense = 4,
}

export interface Account {
  id: string;
  name: string;
  nature: string;
  balance: number;
  // The rubro it belongs to: every account has one
  groupId: string;
  groupName: string;
}

// A rubro: groups accounts of one nature. It takes no entries and has no balance of its own.
export interface AccountGroup {
  id: string;
  name: string;
  nature: string;
  // Sum of its accounts' balances
  balance: number;
  accountCount: number;
  // Only an empty rubro can be archived: it's hidden from lists and new budgets, but past
  // months keep its budget.
  archived: boolean;
}
