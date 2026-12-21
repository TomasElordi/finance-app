import Link from "next/link";
import { ReportLine } from "@/src/features/reports/types/report-line";
import { formatCurrency } from "@/src/features/accounts/utils/format";
import { cn } from "@/src/shared/lib/utils";
import { ExpensesView, expensesHref } from "../utils/expenses-filter";
import { formatShare } from "../utils/pie-slices";

// One bar of the distribution: a rubro (with its accounts, when it has several) or an account
// (with its rubro's name).
export interface DistributionItem {
  id: string;
  name: string;
  detail?: string;
  amount: number;
  breakdown?: ReportLine[];
}

interface ExpenseDistributionProps {
  items: DistributionItem[];
  total: number;
  year: number;
  month: number;
  view: ExpensesView;
  selectedId?: string;
  // The color of each item's pie slice; an item without a slice has none
  colors: Record<string, string>;
}

export default function ExpenseDistribution({
  items,
  total,
  year,
  month,
  view,
  selectedId,
  colors,
}: ExpenseDistributionProps) {
  if (items.length === 0) {
    return <p className="text-sm text-muted-foreground py-4">Sin gastos en el período.</p>;
  }

  const sorted = [...items].sort((a, b) => b.amount - a.amount);
  const max = Math.max(...sorted.map((l) => l.amount), 0);

  return (
    <ul className="flex flex-col gap-1">
      {sorted.map((item) => {
        const selected = item.id === selectedId;
        const width = max > 0 ? Math.max((item.amount / max) * 100, 0) : 0;
        return (
          <li key={item.id}>
            <Link
              href={expensesHref(year, month, { view, id: selected ? undefined : item.id })}
              scroll={false}
              aria-current={selected ? "true" : undefined}
              className={cn(
                "flex flex-col gap-1.5 rounded-lg px-3 py-2 transition-colors hover:bg-accent",
                selected && "bg-accent",
              )}
            >
              <div className="flex items-baseline justify-between gap-3 text-sm">
                <span className="flex min-w-0 items-baseline gap-2">
                  <span
                    aria-hidden="true"
                    className="size-2.5 shrink-0 rounded-full"
                    style={{ backgroundColor: colors[item.id] }}
                  />
                  <span className={cn("truncate", selected && "font-semibold")}>{item.name}</span>
                  {item.detail && (
                    <span className="truncate text-xs text-muted-foreground">{item.detail}</span>
                  )}
                </span>
                <span className="shrink-0 tabular-nums">
                  {formatCurrency(item.amount)}
                  <span className="ml-2 text-muted-foreground">{formatShare(item.amount, total)}</span>
                </span>
              </div>
              <div className="h-1.5 w-full rounded-full bg-muted">
                <div
                  className={cn(
                    "h-full rounded-full",
                    selected ? "bg-foreground" : "bg-[var(--chart-2)]",
                  )}
                  style={{ width: `${width}%` }}
                />
              </div>
              {selected && item.breakdown && (
                <ul className="flex flex-col gap-0.5 pt-1 text-xs text-muted-foreground">
                  {item.breakdown.map((account) => (
                    <li key={account.accountId} className="flex justify-between gap-3">
                      <span className="truncate">{account.accountName}</span>
                      <span className="shrink-0 tabular-nums">{formatCurrency(account.amount)}</span>
                    </li>
                  ))}
                </ul>
              )}
            </Link>
          </li>
        );
      })}
    </ul>
  );
}
