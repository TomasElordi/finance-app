import { ReportLine } from "@/src/features/reports/types/report-line";

// A budgeted rubro in a month: what was budgeted, what its accounts spent, and each account.
export interface BudgetSummaryItem {
  groupId: string;
  groupName: string;
  budgetedAmount: number;
  actualAmount: number;
  percentage: number;
  accounts: ReportLine[];
}
