import { getAccountGroups } from "@/src/features/accounts/data/get-account-groups";
import { getAccounts } from "@/src/features/accounts/data/get-accounts";
import { BudgetView as BudgetViewMode } from "../utils/budget-view";
import { getBudgets } from "../data/get-budgets";
import { getPeriodSummary } from "../data/get-period-summary";
import { getPeriodOverview } from "../data/get-period-overview";
import BudgetView from "./budget-view";

interface BudgetSectionProps {
  year: number;
  month: number;
  view: BudgetViewMode;
}

export default async function BudgetSection({ year, month, view }: BudgetSectionProps) {
  const previousDate = new Date(year, month - 2, 1);
  const previousYear = previousDate.getFullYear();
  const previousMonth = previousDate.getMonth() + 1;

  const [groups, accounts, budgets, summary, overview, previousBudgets] = await Promise.all([
    getAccountGroups(),
    getAccounts(),
    getBudgets(year, month),
    getPeriodSummary(year, month),
    getPeriodOverview(year, month),
    getBudgets(previousYear, previousMonth),
  ]);

  return (
    <BudgetView
      groups={groups}
      accounts={accounts}
      budgets={budgets}
      summary={summary}
      overview={overview}
      year={year}
      month={month}
      view={view}
      hasPreviousBudgets={previousBudgets.length > 0}
    />
  );
}
