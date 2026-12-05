import { ReportGroupLine } from "./report-line";

export interface IncomeStatement {
  year: number;
  month: number;
  income: ReportGroupLine[];
  expenses: ReportGroupLine[];
  totalIncome: number;
  totalExpenses: number;
  netResult: number;
}
