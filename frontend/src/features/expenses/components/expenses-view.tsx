import PeriodSelector from "@/src/features/budget/components/period-selector";
import { AccountMovement, MonthlyAmount } from "../types/expenses";
import { ExpensesView as ExpensesViewKind } from "../utils/expenses-filter";
import { expensePie } from "../utils/pie-slices";
import ExpensesTotal from "./expenses-total";
import ExpenseDistribution, { DistributionItem } from "./expense-distribution";
import ExpensePieChart from "./expense-pie-chart";
import ExpenseTrendChart from "./expense-trend-chart";
import AccountMovements from "./account-movements";
import ExpensesViewTabs from "./expenses-view-tabs";

interface ExpensesViewProps {
  year: number;
  month: number;
  view: ExpensesViewKind;
  totalExpenses: number;
  items: DistributionItem[];
  totalTrend: MonthlyAmount[];
  selected?: {
    item: DistributionItem;
    trend: MonthlyAmount[];
    movements: AccountMovement[];
  };
}

export default function ExpensesView({
  year,
  month,
  view,
  totalExpenses,
  items,
  totalTrend,
  selected,
}: ExpensesViewProps) {
  const item = selected?.item;
  const pie = expensePie(items);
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
          <ExpensesViewTabs view={view} year={year} month={month} />
          <ExpensePieChart
            pie={pie}
            total={totalExpenses}
            year={year}
            month={month}
            view={view}
            selectedId={item?.id}
          />
          <ExpenseDistribution
            items={items}
            total={totalExpenses}
            year={year}
            month={month}
            view={view}
            selectedId={item?.id}
            colors={pie.colors}
          />
        </section>

        <section className="flex min-w-0 flex-col gap-3">
          <h2 className="text-sm font-semibold text-muted-foreground">
            {item ? `Últimos 12 meses · ${item.name}` : "Últimos 12 meses · Total"}
          </h2>
          <ExpenseTrendChart
            data={selected?.trend ?? totalTrend}
            year={year}
            month={month}
            filter={{ view, id: item?.id }}
          />
        </section>
      </div>

      {selected && item && (
        <section className="flex min-w-0 flex-col gap-3">
          <h2 className="text-sm font-semibold text-muted-foreground">Movimientos · {item.name}</h2>
          <AccountMovements
            movements={selected.movements}
            // A rubro with several accounts names the account of each movement
            showAccount={view === "rubro" && item.breakdown !== undefined}
          />
        </section>
      )}
    </div>
  );
}
