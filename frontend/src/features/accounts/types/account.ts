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
  // Frozen and out of the selectors: it takes no entries or card purchases until it's
  // unarchived, but keeps its movements. Only an account with a zero balance can be archived.
  archived: boolean;
  // Expense accounts: the day of the month its budget is usually paid, for the cash flow.
  expectedDay: number | null;
}

// A rubro: groups accounts of one nature. It takes no entries and has no balance of its own.
export interface AccountGroup {
  id: string;
  name: string;
  nature: string;
  // Sum of its accounts' balances
  balance: number;
  // Archived accounts included
  accountCount: number;
  // Only a rubro whose accounts are all archived can be archived: it's hidden from lists and
  // new budgets, but past months keep its budget.
  archived: boolean;
  // Asset rubros: its accounts are cash (Disponibilidades), the money the cash flow follows.
  isCash: boolean;
}
