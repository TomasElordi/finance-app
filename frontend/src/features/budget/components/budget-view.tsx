import { Account, AccountGroup } from "@/src/features/accounts/types/account";
import { Budget } from "../types/budget";
import { BudgetSummaryItem } from "../types/period-summary";
import { BudgetOverview } from "../types/period-overview";
import PeriodSelector from "./period-selector";
import BudgetSheet from "./budget-sheet";
import BudgetCharts from "./budget-charts";
import BudgetOverviewCards from "./budget-overview-cards";
import ReplicateBudgetButton from "./replicate-budget-button";
import BudgetViewTabs from "./budget-view-tabs";
import { BudgetView as BudgetViewMode } from "../utils/budget-view";
import { Target } from "lucide-react";

interface BudgetViewProps {
  groups: AccountGroup[];
  accounts: Account[];
  budgets: Budget[];
  summary: BudgetSummaryItem[];
  overview: BudgetOverview;
  year: number;
  month: number;
  view: BudgetViewMode;
  hasPreviousBudgets: boolean;
}

export default function BudgetView({
  groups,
  accounts,
  budgets,
  summary,
  overview,
  year,
  month,
  view,
  hasPreviousBudgets,
}: BudgetViewProps) {
  const hasExistingBudgets = budgets.length > 0;
  const canReplicate = !hasExistingBudgets && hasPreviousBudgets;

  return (
    <div className="p-6 flex flex-col gap-6">
      <div className="flex items-center justify-between">
        <h1 className="text-2xl font-semibold">Presupuesto</h1>
        <div className="flex items-center gap-3">
          {/* Future months can be budgeted ahead of time. */}
          <PeriodSelector year={year} month={month} allowFuture />
          <BudgetSheet
            groups={groups}
            accounts={accounts}
            budgets={budgets}
            year={year}
            month={month}
            hasExistingBudgets={hasExistingBudgets}
          />
        </div>
      </div>

      <BudgetOverviewCards {...overview} />

      {hasExistingBudgets ? (
        <div className="flex flex-col gap-4">
          <BudgetViewTabs view={view} year={year} month={month} />
          <BudgetCharts items={summary} view={view} />
        </div>
      ) : (
        <div className="flex flex-col items-center justify-center gap-4 py-24 text-center">
          <div className="rounded-full bg-muted p-4">
            <Target className="h-8 w-8 text-muted-foreground" />
          </div>
          <div className="flex flex-col gap-1">
            <p className="font-medium">No hay presupuesto para este período</p>
            <p className="text-sm text-muted-foreground">
              Definí cuánto querés gastar en cada cuenta y seguí tu progreso por cuenta y por rubro.
            </p>
          </div>
          {canReplicate && <ReplicateBudgetButton year={year} month={month} />}
        </div>
      )}
    </div>
  );
}
