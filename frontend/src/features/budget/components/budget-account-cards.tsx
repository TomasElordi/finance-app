import { BudgetAccountCard } from "../utils/account-cards";
import { Card, CardContent, CardHeader, CardTitle } from "@/src/shared/components/ui/card";
import { formatCurrency } from "@/src/features/accounts/utils/format";
import BudgetProgressBar from "./budget-progress-bar";

export default function BudgetAccountCards({ cards }: { cards: BudgetAccountCard[] }) {
  if (cards.length === 0) {
    return (
      <p className="text-sm text-muted-foreground text-center py-8">
        No hay presupuestos definidos para este período.
      </p>
    );
  }

  return (
    <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
      {cards.map((card) => (
        <Card key={card.accountId}>
          <CardHeader className="pb-2">
            <CardTitle className="text-sm font-medium">{card.accountName}</CardTitle>
            <span className="text-xs text-muted-foreground">{card.groupName}</span>
          </CardHeader>
          <CardContent className="flex flex-col gap-3">
            <div className="flex justify-between text-sm">
              <span className="text-muted-foreground">Gastado</span>
              <span className="font-semibold tabular-nums">{formatCurrency(card.actualAmount)}</span>
            </div>
            {card.budgetedAmount === null || card.percentage === null ? (
              <div className="flex justify-between text-sm">
                <span className="text-muted-foreground">Presupuestado</span>
                <span className="text-muted-foreground">Sin presupuesto</span>
              </div>
            ) : (
              <>
                <div className="flex justify-between text-sm">
                  <span className="text-muted-foreground">Presupuestado</span>
                  <span className="tabular-nums">{formatCurrency(card.budgetedAmount)}</span>
                </div>
                <BudgetProgressBar percentage={card.percentage} />
              </>
            )}
          </CardContent>
        </Card>
      ))}
    </div>
  );
}
