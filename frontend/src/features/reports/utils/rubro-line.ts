import { ReportGroupLine } from "../types/report-line";

// A rubro whose only account has its own name (as the migration left every account) reads
// as a plain account: there's nothing to expand.
export function hasBreakdown(line: ReportGroupLine): boolean {
  return line.accounts.length > 1 || (line.accounts.length === 1 && line.accounts[0].accountName !== line.groupName);
}
