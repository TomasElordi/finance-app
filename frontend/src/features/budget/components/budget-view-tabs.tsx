import Link from "next/link";
import { cn } from "@/src/shared/lib/utils";
import { BudgetView, budgetHref } from "../utils/budget-view";

interface BudgetViewTabsProps {
  view: BudgetView;
  year: number;
  month: number;
}

const TABS: { view: BudgetView; label: string }[] = [
  { view: "rubro", label: "Por rubro" },
  { view: "cuenta", label: "Por cuenta" },
];

// Switching the grouping keeps the period.
export default function BudgetViewTabs({ view, year, month }: BudgetViewTabsProps) {
  return (
    <div className="inline-flex w-fit items-center gap-1 rounded-lg border bg-muted/40 p-1">
      {TABS.map((tab) => (
        <Link
          key={tab.view}
          href={budgetHref(year, month, tab.view)}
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
