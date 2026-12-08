import { BudgetSummaryItem } from "../types/period-summary";
import { Card, CardContent, CardHeader, CardTitle } from "@/src/shared/components/ui/card";
import { formatCurrency } from "@/src/features/accounts/utils/format";
import { statusTextColor } from "../utils/budget-status";
import BudgetProgressBar from "./budget-progress-bar";

export default function BudgetProgressCards({ items }: { items: BudgetSummaryItem[] }) {
  if (items.length === 0) {
    return (
      <p className="text-sm text-muted-foreground text-center py-8">
        No hay presupuestos definidos para este período.
      </p>
    );
  }

  return (
    <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
      {items.map((item) => (
        <Card key={item.groupId}>
          <CardHeader className="pb-2">
            <CardTitle className="text-sm font-medium">{item.groupName}</CardTitle>
          </CardHeader>
          <CardContent className="flex flex-col gap-3">
            <div className="flex justify-between text-sm">
              <span className="text-muted-foreground">Gastado</span>
              <span className="font-semibold tabular-nums">{formatCurrency(item.actualAmount)}</span>
            </div>
            <div className="flex justify-between text-sm">
              <span className="text-muted-foreground">Presupuestado</span>
              <span className="tabular-nums">{formatCurrency(item.budgetedAmount)}</span>
            </div>
            <BudgetProgressBar percentage={item.percentage} />
            {item.accounts.length > 0 && (
              <ul className="flex flex-col gap-1 border-t pt-2 text-xs text-muted-foreground">
                {item.accounts.map((a) => (
                  <li key={a.accountId} className="flex justify-between gap-2">
                    <span className="truncate">{a.accountName}</span>
                    {a.budgetedAmount === null ? (
                      <span className="shrink-0 tabular-nums">
                        {formatCurrency(a.actualAmount)} · sin presupuesto
                      </span>
                    ) : (
                      <span className="shrink-0 tabular-nums">
                        <span className={a.percentage !== null ? statusTextColor(a.percentage) : undefined}>
                          {formatCurrency(a.actualAmount)}
                        </span>
                        {" / "}
                        {formatCurrency(a.budgetedAmount)}
                      </span>
                    )}
                  </li>
                ))}
              </ul>
            )}
          </CardContent>
        </Card>
      ))}
    </div>
  );
}
