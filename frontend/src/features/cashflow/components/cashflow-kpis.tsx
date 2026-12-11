import { Card, CardContent, CardHeader, CardTitle } from "@/src/shared/components/ui/card";
import { formatCurrency } from "@/src/features/accounts/utils/format";
import { cn } from "@/src/shared/lib/utils";
import { CalendarCheck, TrendingDown, Wallet } from "lucide-react";
import { Cashflow, CashflowPeriod } from "../types/cashflow";
import { formatDay, STATUS_STYLES } from "../utils/cashflow";

const LABELS: Record<CashflowPeriod, { balance: string; floor: string; monthEnd: string; since: string }> = {
  past: { balance: "Liquidez al cierre", floor: "Piso del mes", monthEnd: "Cierre del mes", since: "el inicio" },
  current: { balance: "Liquidez actual", floor: "Piso proyectado", monthEnd: "Cierre proyectado del mes", since: "hoy" },
  next: { balance: "Liquidez proyectada al inicio", floor: "Piso proyectado", monthEnd: "Cierre proyectado del mes", since: "el inicio" },
};

export default function CashflowKpis({ flow, period }: { flow: Cashflow; period: CashflowPeriod }) {
  const status = STATUS_STYLES[flow.status];
  const labels = LABELS[period];
  return (
    <div className="grid grid-cols-1 gap-3 sm:grid-cols-3">
      <Card>
        <CardHeader className="flex flex-row items-center justify-between pb-2">
          <CardTitle className="text-sm font-medium text-muted-foreground">
            {labels.balance}
          </CardTitle>
          <Wallet className="size-4 text-blue-500" />
        </CardHeader>
        <CardContent>
          <span className="text-xl font-bold tabular-nums">{formatCurrency(flow.currentBalance)}</span>
          <p className="mt-1 text-xs text-muted-foreground">{flow.cashAccounts.join(" + ")}</p>
        </CardContent>
      </Card>
      <Card>
        <CardHeader className="flex flex-row items-center justify-between pb-2">
          <CardTitle className="text-sm font-medium text-muted-foreground">{labels.floor}</CardTitle>
          <TrendingDown className={cn("size-4", status.className)} />
        </CardHeader>
        <CardContent>
          <span className={cn("text-xl font-bold tabular-nums", status.className)}>{formatCurrency(flow.floorBalance)}</span>
          <p className="mt-1 text-xs text-muted-foreground">
            El {formatDay(flow.floorDate)} · <span className={status.className}>{status.label}</span>
            {flow.cashCushion !== null && ` (colchón ${formatCurrency(flow.cashCushion)})`}
          </p>
        </CardContent>
      </Card>
      <Card>
        <CardHeader className="flex flex-row items-center justify-between pb-2">
          <CardTitle className="text-sm font-medium text-muted-foreground">{labels.monthEnd}</CardTitle>
          <CalendarCheck className="size-4 text-emerald-500" />
        </CardHeader>
        <CardContent>
          <span className="text-xl font-bold tabular-nums">{formatCurrency(flow.monthEndBalance)}</span>
          <p className="mt-1 text-xs text-muted-foreground">
            {flow.monthEndBalance - flow.currentBalance >= 0 ? "+" : ""}
            {formatCurrency(flow.monthEndBalance - flow.currentBalance)} desde {labels.since}
          </p>
        </CardContent>
      </Card>
    </div>
  );
}
