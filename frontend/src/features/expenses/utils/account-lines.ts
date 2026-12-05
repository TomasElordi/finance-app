import { ReportGroupLine } from "@/src/features/reports/types/report-line";

export interface ExpenseAccountLine {
  accountId: string;
  accountName: string;
  groupName: string;
  amount: number;
}

// The month's expenses by account: every account of every rubro, each with its rubro's name.
export function accountLines(rubros: ReportGroupLine[]): ExpenseAccountLine[] {
  return rubros.flatMap((rubro) =>
    rubro.accounts.map((account) => ({
      accountId: account.accountId,
      accountName: account.accountName,
      groupName: rubro.groupName,
      amount: account.amount,
    })),
  );
}
