import { ReportGroupLine } from "@/src/features/reports/types/report-line";
import { hasBreakdown } from "@/src/features/reports/utils/rubro-line";
import PeriodSelector from "@/src/features/budget/components/period-selector";
import { AccountMovement, MonthlyAmount } from "../types/expenses";
import ExpensesTotal from "./expenses-total";
import ExpenseDistribution from "./expense-distribution";
import ExpenseTrendChart from "./expense-trend-chart";
import AccountMovements from "./account-movements";

interface ExpensesViewProps {
  year: number;
  month: number;
  totalExpenses: number;
  byRubro: ReportGroupLine[];
  totalTrend: MonthlyAmount[];
  selectedRubro?: {
    line: ReportGroupLine;
    trend: MonthlyAmount[];
    movements: AccountMovement[];
  };
}

export default function ExpensesView({
  year,
  month,
  totalExpenses,
  byRubro,
  totalTrend,
  selectedRubro,
}: ExpensesViewProps) {
  const selected = selectedRubro?.line;
  const previous = totalTrend.length >= 2 ? totalTrend[totalTrend.length - 2] : undefined;

  return (
    <div className="p-6 flex flex-col gap-8">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h1 className="text-2xl font-semibold">Gastos</h1>
        <PeriodSelector year={year} month={month} />
      </div>

      <ExpensesTotal total={totalExpenses} previous={previous} />

      <div className="grid grid-cols-1 gap-8 lg:grid-cols-2">
        <section className="flex min-w-0 flex-col gap-3">
          <h2 className="text-sm font-semibold text-muted-foreground">Por rubro</h2>
          <ExpenseDistribution
            lines={byRubro}
            total={totalExpenses}
            year={year}
            month={month}
            selectedGroupId={selected?.groupId}
          />
        </section>

        <section className="flex min-w-0 flex-col gap-3">
          <h2 className="text-sm font-semibold text-muted-foreground">
            {selected
              ? `Últimos 12 meses · ${selected.groupName}`
              : "Últimos 12 meses · Total"}
          </h2>
          <ExpenseTrendChart
            data={selectedRubro?.trend ?? totalTrend}
            year={year}
            month={month}
            groupId={selected?.groupId}
          />
        </section>
      </div>

      {selectedRubro && selected && (
        <section className="flex min-w-0 flex-col gap-3">
          <h2 className="text-sm font-semibold text-muted-foreground">
            Movimientos · {selected.groupName}
          </h2>
          <AccountMovements
            movements={selectedRubro.movements}
            showAccount={hasBreakdown(selected)}
          />
        </section>
      )}
    </div>
  );
}
