import Link from "next/link";
import { cn } from "@/src/shared/lib/utils";
import { ExpensesView, expensesHref } from "../utils/expenses-filter";

interface ExpensesViewTabsProps {
  view: ExpensesView;
  year: number;
  month: number;
}

const TABS: { view: ExpensesView; label: string }[] = [
  { view: "rubro", label: "Por rubro" },
  { view: "cuenta", label: "Por cuenta" },
];

// Switching the grouping keeps the period and drops the selection.
export default function ExpensesViewTabs({ view, year, month }: ExpensesViewTabsProps) {
  return (
    <div className="inline-flex w-fit items-center gap-1 rounded-lg border bg-muted/40 p-1">
      {TABS.map((tab) => (
        <Link
          key={tab.view}
          href={expensesHref(year, month, { view: tab.view })}
          scroll={false}
          aria-current={view === tab.view ? "page" : undefined}
          className={cn(
            "rounded-md px-3 py-1 text-sm font-medium transition-colors",
            view === tab.view ? "bg-background shadow-sm" : "text-muted-foreground hover:text-foreground",
          )}
        >
          {tab.label}
        </Link>
      ))}
    </div>
  );
}
