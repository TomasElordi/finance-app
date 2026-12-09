import { formatCurrency } from "@/src/features/accounts/utils/format";
import { cn } from "@/src/shared/lib/utils";
import { CashflowDay } from "../types/cashflow";
import { formatDay, formatMonth, MOVEMENT_KIND_LABELS, upcomingRows, variableByMonth } from "../utils/cashflow";

// The concrete movements still to come, plus the variable spending spread over each month.
export default function UpcomingMovements({ days }: { days: CashflowDay[] }) {
  const rows = upcomingRows(days);
  const variable = variableByMonth(days);
  if (rows.length === 0 && variable.length === 0) {
    return <p className="text-sm text-muted-foreground">No hay movimientos proyectados.</p>;
  }

  return (
    <div className="flex flex-col gap-3">
      <div className="overflow-x-auto rounded-lg border">
        <table className="w-full text-sm">
          <thead className="bg-muted/40 text-xs text-muted-foreground">
            <tr>
              <th className="px-3 py-2 text-left font-medium">Fecha</th>
              <th className="px-3 py-2 text-left font-medium">Tipo</th>
              <th className="px-3 py-2 text-left font-medium">Movimiento</th>
              <th className="px-3 py-2 text-right font-medium">Monto</th>
            </tr>
          </thead>
          <tbody>
            {rows.map(({ date, movement }, i) => (
              <tr key={i} className="border-t">
                <td className="whitespace-nowrap px-3 py-2 tabular-nums">{formatDay(date)}</td>
                <td className="px-3 py-2 text-muted-foreground">{MOVEMENT_KIND_LABELS[movement.kind]}</td>
                <td className="px-3 py-2">
                  {movement.title}
                  {movement.overdue && <span className="ml-2 text-xs text-amber-600 dark:text-amber-400">atrasado</span>}
                  {movement.assumed && <span className="ml-2 text-xs text-muted-foreground">supuesto</span>}
                </td>
                <td className={cn("px-3 py-2 text-right tabular-nums", movement.amount >= 0 ? "text-emerald-600 dark:text-emerald-400" : "")}>
                  {formatCurrency(movement.amount)}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {variable.map((v) => (
        <p key={v.month} className="text-xs text-muted-foreground">
          Gasto variable estimado de {formatMonth(v.month)}: {formatCurrency(v.total)} repartido en {v.days} días (
          {formatCurrency(v.total / v.days)} por día).
        </p>
      ))}
    </div>
  );
}
