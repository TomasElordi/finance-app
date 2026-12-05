export interface Budget {
  id: string;
  // Expense rubro
  groupId: string;
  groupName: string;
  year: number;
  month: number;
  amount: number;
}
