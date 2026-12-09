import { Account } from "@/src/features/accounts/types/account";
import { formatCurrency } from "@/src/features/accounts/utils/format";
import { cn } from "@/src/shared/lib/utils";
import { CashflowEvent } from "../types/cashflow";
import { formatDay } from "../utils/cashflow";
import ConfirmEventSheet from "./confirm-event-sheet";
import { DeleteEventButton } from "./event-buttons";
import EventSheet from "./event-sheet";

interface CashflowEventsProps {
  events: CashflowEvent[];
  cashAccounts: Account[];
  counterpartAccounts: Account[];
  defaultDate: string;
}

export default function CashflowEvents({ events, cashAccounts, counterpartAccounts, defaultDate }: CashflowEventsProps) {
  if (events.length === 0) {
    return (
      <p className="text-sm text-muted-foreground">
        No hay eventos este mes. Cargá el sueldo, el aguinaldo o cualquier ingreso o egreso que el presupuesto no cubra.
      </p>
    );
  }

  return (
    <div className="flex flex-col divide-y rounded-lg border">
      {events.map((event) => (
        <div key={event.id} className="flex flex-wrap items-center justify-between gap-2 px-3 py-2">
          <div className="flex min-w-0 flex-col">
            <span className="text-sm">
              <span className="mr-2 tabular-nums text-muted-foreground">{formatDay(event.date)}</span>
              {event.title}
              {event.repeats && <span className="ml-2 text-xs text-muted-foreground">mensual</span>}
            </span>
            <span className="text-xs text-muted-foreground">
              {event.accountName}
              {event.counterpartAccountName && ` ↔ ${event.counterpartAccountName}`}
              {" · "}
              {event.confirmed ? "Confirmado" : "Pendiente"}
            </span>
          </div>
          <div className="flex items-center gap-1">
            <span
              className={cn(
                "mr-2 text-sm tabular-nums",
                event.type === "Inflow" ? "text-emerald-600 dark:text-emerald-400" : "",
                event.confirmed && "text-muted-foreground",
              )}
            >
              {formatCurrency(event.type === "Inflow" ? event.amount : -event.amount)}
            </span>
            {!event.confirmed && (
              <>
                <ConfirmEventSheet event={event} counterpartAccounts={counterpartAccounts} />
                <EventSheet
                  event={event}
                  cashAccounts={cashAccounts}
                  counterpartAccounts={counterpartAccounts}
                  defaultDate={defaultDate}
                />
              </>
            )}
            <DeleteEventButton event={event} />
          </div>
        </div>
      ))}
    </div>
  );
}
