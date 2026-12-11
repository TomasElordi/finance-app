import Link from "next/link";
import { AlertTriangle, Landmark } from "lucide-react";
import { Account } from "@/src/features/accounts/types/account";
import PeriodSelector from "@/src/features/budget/components/period-selector";
import { Button } from "@/src/shared/components/ui/button";
import { PAGES } from "@/src/shared/lib/pages";
import { Cashflow, CashflowEvent } from "../types/cashflow";
import { periodOf } from "../utils/cashflow";
import CardStatements from "./card-statements";
import CashflowChart from "./cashflow-chart";
import CashflowEvents from "./cashflow-events";
import CashflowKpis from "./cashflow-kpis";
import CushionSheet from "./cushion-sheet";
import { ReplicateEventsButton } from "./event-buttons";
import EventSheet from "./event-sheet";
import ExpectedDaysSheet, { BudgetedAccount } from "./expected-days-sheet";
import UpcomingMovements from "./upcoming-movements";

interface CashflowViewProps {
  flow: Cashflow;
  events: CashflowEvent[];
  cashAccounts: Account[];
  counterpartAccounts: Account[];
  budgeted: BudgetedAccount[];
  year: number;
  month: number;
}

export default function CashflowView({ flow, events, cashAccounts, counterpartAccounts, budgeted, year, month }: CashflowViewProps) {
  const period = periodOf(flow, year, month);
  const isCurrent = period === "current";
  // A new event defaults to today in the current month, or to the 1st of a past or next one.
  const defaultDate = isCurrent ? flow.today : flow.from;

  return (
    <div className="p-6 flex flex-col gap-8">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h1 className="text-2xl font-semibold">Flujo de caja</h1>
        <div className="flex flex-wrap items-center gap-2">
          <PeriodSelector year={year} month={month} maxMonthsAhead={1} />
          {flow.hasCashAccounts && (
            <>
              <ExpectedDaysSheet budgeted={budgeted} />
              <CushionSheet cushion={flow.cashCushion} />
            </>
          )}
        </div>
      </div>

      {!flow.hasCashAccounts ? (
        <div className="flex flex-col items-center justify-center gap-4 py-24 text-center">
          <div className="rounded-full bg-muted p-4">
            <Landmark className="h-8 w-8 text-muted-foreground" />
          </div>
          <div className="flex max-w-md flex-col gap-1">
            <p className="font-medium">Elegí qué es Disponibilidades</p>
            <p className="text-sm text-muted-foreground">
              En Cuentas, marcá como Disponibilidades los rubros de Activo con la plata que usás día a día (Mercado Pago,
              Caja). El flujo de caja sigue el saldo de esas cuentas.
            </p>
          </div>
          <Button asChild variant="outline">
            <Link href={PAGES.ACCOUNTS}>Ir a Cuentas</Link>
          </Button>
        </div>
      ) : (
        <>
          {flow.warnings.length > 0 && (
            <div className="flex flex-col gap-1 rounded-lg border border-amber-500/40 bg-amber-500/5 px-4 py-3 text-sm">
              {flow.warnings.map((w) => (
                <p key={w} className="flex items-start gap-2">
                  <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0 text-amber-600" />
                  {w}
                </p>
              ))}
            </div>
          )}

          <CashflowKpis flow={flow} period={period} />

          <section className="flex flex-col gap-3">
            <div className="flex items-center justify-between">
              <h2 className="text-sm font-semibold text-muted-foreground">Saldo diario</h2>
              <p className="text-xs text-muted-foreground">
                Línea llena: real · punteada: proyectado · <span className="text-amber-500">ámbar</span>: bajo el colchón
              </p>
            </div>
            <CashflowChart days={flow.days} today={flow.today} cushion={flow.cashCushion} />
          </section>

          {period !== "past" && (
            <section className="flex flex-col gap-3">
              <h2 className="text-sm font-semibold text-muted-foreground">Próximos movimientos</h2>
              <UpcomingMovements days={flow.days} />
            </section>
          )}

          {period !== "past" && flow.cardStatements.length > 0 && (
            <section className="flex flex-col gap-3">
              <h2 className="text-sm font-semibold text-muted-foreground">Resúmenes de tarjeta</h2>
              <CardStatements statements={flow.cardStatements} today={flow.today} />
            </section>
          )}

          <section className="flex flex-col gap-3">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <h2 className="text-sm font-semibold text-muted-foreground">Eventos puntuales del mes</h2>
              <div className="flex items-start gap-2">
                <ReplicateEventsButton year={year} month={month} />
                <EventSheet cashAccounts={cashAccounts} counterpartAccounts={counterpartAccounts} defaultDate={defaultDate} />
              </div>
            </div>
            <CashflowEvents
              events={events}
              cashAccounts={cashAccounts}
              counterpartAccounts={counterpartAccounts}
              defaultDate={defaultDate}
            />
          </section>
        </>
      )}
    </div>
  );
}
