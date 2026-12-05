export interface MonthlyAmount {
  year: number;
  month: number;
  amount: number;
}

export interface AccountMovement {
  accountId: string;
  accountName: string;
  entryId: string;
  entryTitle: string;
  date: string;
  type: "Credit" | "Debit";
  amount: number;
}
