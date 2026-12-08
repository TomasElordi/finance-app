// Monthly budget of one expense account. A rubro has no budget of its own: its budget is the
// sum of its accounts'.
export interface Budget {
  id: string;
  accountId: string;
  accountName: string;
  // The account's current rubro
  groupId: string;
  groupName: string;
  year: number;
  month: number;
  amount: number;
}
