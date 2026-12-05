export interface ReportLine {
  accountId: string;
  accountName: string;
  amount: number;
}

// A rubro in a report: the total of its accounts, and each account.
export interface ReportGroupLine {
  groupId: string;
  groupName: string;
  amount: number;
  accounts: ReportLine[];
}
