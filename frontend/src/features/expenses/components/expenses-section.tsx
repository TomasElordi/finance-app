import { getIncomeStatement } from "@/src/features/reports/data/get-income-statement";
import { getExpenseTrend } from "../data/get-expense-trend";
import { getAccountMovements } from "../data/get-account-movements";
import ExpensesView from "./expenses-view";

interface ExpensesSectionProps {
  year: number;
  month: number;
  groupId?: string;
}

export default async function ExpensesSection({ year, month, groupId }: ExpensesSectionProps) {
  const [incomeStatement, totalTrend, rubroTrend, movements] = await Promise.all([
    getIncomeStatement(year, month),
    getExpenseTrend(year, month),
    groupId ? getExpenseTrend(year, month, groupId) : null,
    groupId ? getAccountMovements(groupId, year, month) : null,
  ]);

  // The selected rubro only counts when it's one of the month's expense rubros: an id from
  // elsewhere (or another user's) shows the plain view.
  const selectedLine = groupId
    ? incomeStatement.expenses.find((line) => line.groupId === groupId)
    : undefined;

  return (
    <ExpensesView
      year={year}
      month={month}
      totalExpenses={incomeStatement.totalExpenses}
      byRubro={incomeStatement.expenses}
      totalTrend={totalTrend}
      selectedRubro={
        selectedLine && rubroTrend && movements
          ? { line: selectedLine, trend: rubroTrend, movements }
          : undefined
      }
    />
  );
}
