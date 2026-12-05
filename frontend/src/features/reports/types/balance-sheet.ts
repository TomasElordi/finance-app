import { ReportGroupLine } from "./report-line";

export interface BalanceSheet {
  year: number;
  assets: ReportGroupLine[];
  liabilities: ReportGroupLine[];
  equity: ReportGroupLine[];
  totalAssets: number;
  totalLiabilities: number;
  totalEquity: number;
}
