import { ChevronRight } from "lucide-react";
import { ReportGroupLine } from "../types/report-line";
import { formatCurrency } from "@/src/features/accounts/utils/format";
import { hasBreakdown } from "../utils/rubro-line";

interface ReportLineListProps {
  title: string;
  lines: ReportGroupLine[];
  emptyLabel?: string;
}

// One row per rubro; a rubro with several accounts opens to show each of them.
export default function ReportLineList({
  title,
  lines,
  emptyLabel = "Sin movimientos",
}: ReportLineListProps) {
  return (
    <div className="flex flex-col gap-2">
      <h3 className="text-sm font-semibold text-muted-foreground">{title}</h3>
      {lines.length === 0 ? (
        <p className="text-sm text-muted-foreground py-4">{emptyLabel}</p>
      ) : (
        lines.map((line) =>
          hasBreakdown(line) ? (
            <details key={line.groupId} className="group rounded-lg border bg-card">
              <summary className="flex cursor-pointer list-none items-center justify-between gap-2 px-4 py-3">
                <span className="flex items-center gap-1 font-medium">
                  <ChevronRight className="h-4 w-4 transition-transform group-open:rotate-90" />
                  {line.groupName}
                </span>
                <span className="text-sm font-semibold tabular-nums">{formatCurrency(line.amount)}</span>
              </summary>
              <ul className="flex flex-col border-t px-4 py-2">
                {line.accounts.map((account) => (
                  <li key={account.accountId} className="flex items-center justify-between py-1 pl-5 text-sm">
                    <span className="text-muted-foreground">{account.accountName}</span>
                    <span className="tabular-nums">{formatCurrency(account.amount)}</span>
                  </li>
                ))}
              </ul>
            </details>
          ) : (
            <div
              key={line.groupId}
              className="flex items-center justify-between rounded-lg border bg-card px-4 py-3"
            >
              <span className="font-medium">{line.groupName}</span>
              <span className="text-sm font-semibold tabular-nums">{formatCurrency(line.amount)}</span>
            </div>
          ),
        )
      )}
    </div>
  );
}
