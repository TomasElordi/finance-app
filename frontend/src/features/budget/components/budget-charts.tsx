import { BudgetSummaryItem } from "../types/period-summary";
import { BudgetView } from "../utils/budget-view";
import { budgetAccountCards } from "../utils/account-cards";
import BudgetBarChart from "./budget-bar-chart";
import BudgetProgressCards from "./budget-progress-cards";
import BudgetAccountCards from "./budget-account-cards";

export default function BudgetCharts({ items, view }: { items: BudgetSummaryItem[]; view: BudgetView }) {
  if (view === "cuenta") {
    const cards = budgetAccountCards(items);
    return (
      <div className="flex flex-col gap-8">
        <div>
          <h2 className="text-lg font-semibold mb-4">Presupuestado vs Real</h2>
          <BudgetBarChart
            data={cards.map((c) => ({
              name: c.accountName,
              budgetedAmount: c.budgetedAmount ?? 0,
              actualAmount: c.actualAmount,
            }))}
          />
        </div>
        <div>
          <h2 className="text-lg font-semibold mb-4">Progreso por cuenta</h2>
          <BudgetAccountCards cards={cards} />
        </div>
      </div>
    );
  }

  return (
    <div className="flex flex-col gap-8">
      <div>
        <h2 className="text-lg font-semibold mb-4">Presupuestado vs Real</h2>
        <BudgetBarChart
          data={items.map((item) => ({
            name: item.groupName,
            budgetedAmount: item.budgetedAmount,
            actualAmount: item.actualAmount,
          }))}
        />
      </div>
      <div>
        <h2 className="text-lg font-semibold mb-4">Progreso por rubro</h2>
        <BudgetProgressCards items={items} />
      </div>
    </div>
  );
}
