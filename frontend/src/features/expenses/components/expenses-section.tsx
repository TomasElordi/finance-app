import { getIncomeStatement } from "@/src/features/reports/data/get-income-statement";
import { hasBreakdown } from "@/src/features/reports/utils/rubro-line";
import { getExpenseTrend } from "../data/get-expense-trend";
import { getAccountMovements } from "../data/get-account-movements";
import { accountLines } from "../utils/account-lines";
import { ExpensesFilter } from "../utils/expenses-filter";
import { DistributionItem } from "./expense-distribution";
import ExpensesView from "./expenses-view";

interface ExpensesSectionProps {
  year: number;
  month: number;
  filter: ExpensesFilter;
}

export default async function ExpensesSection({ year, month, filter }: ExpensesSectionProps) {
  const selectedId = filter.id;
  const [incomeStatement, totalTrend, selectedTrend, movements] = await Promise.all([
    getIncomeStatement(year, month),
    getExpenseTrend(year, month),
    selectedId ? getExpenseTrend(year, month, filter) : null,
    selectedId ? getAccountMovements({ view: filter.view, id: selectedId }, year, month) : null,
  ]);

  const items: DistributionItem[] =
    filter.view === "cuenta"
      ? accountLines(incomeStatement.expenses).map((line) => ({
          id: line.accountId,
          name: line.accountName,
          // An account named like its rubro (as the migration left them) needs no hint
          detail: line.groupName !== line.accountName ? line.groupName : undefined,
          amount: line.amount,
        }))
      : incomeStatement.expenses.map((line) => ({
          id: line.groupId,
          name: line.groupName,
          amount: line.amount,
          breakdown: hasBreakdown(line) ? line.accounts : undefined,
        }));

  // The selection only counts when it's one of the month's expense rubros or accounts: an id
  // from elsewhere (or another user's) shows the plain view.
  const selectedItem = selectedId ? items.find((item) => item.id === selectedId) : undefined;

  return (
    <ExpensesView
      year={year}
      month={month}
      view={filter.view}
      totalExpenses={incomeStatement.totalExpenses}
      items={items}
      totalTrend={totalTrend}
      selected={
        selectedItem && selectedTrend && movements
          ? { item: selectedItem, trend: selectedTrend, movements }
          : undefined
      }
    />
  );
}
