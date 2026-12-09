"use client";

import { useState, useTransition } from "react";
import Link from "next/link";
import { Check } from "lucide-react";
import { formatCurrency } from "@/src/features/accounts/utils/format";
import { Button } from "@/src/shared/components/ui/button";
import { setCardStatementPaidAction } from "../actions/card-statement-actions";
import { CashflowCardStatement } from "../types/cashflow";
import { formatDay } from "../utils/cashflow";

// Each card statement in the projection, with a button to mark it as paid once the card is paid.
// Registering the payment as an entry is done from the card section.
export default function CardStatements({ statements, today }: { statements: CashflowCardStatement[]; today: string }) {
  return (
    <div className="flex flex-col divide-y rounded-lg border">
      {statements.map((s) => (
        <StatementRow key={`${s.cardId}-${s.year}-${s.month}`} statement={s} today={today} />
      ))}
    </div>
  );
}

function StatementRow({ statement: s, today }: { statement: CashflowCardStatement; today: string }) {
  const [error, setError] = useState<string | null>(null);
  const [isPending, startTransition] = useTransition();
  const overdue = !s.paid && s.dueDate <= today;

  function toggle() {
    startTransition(async () => {
      const result = await setCardStatementPaidAction(s.cardId, s.year, s.month, !s.paid);
      setError(result.status === "error" ? result.message : null);
    });
  }

  return (
    <div className="flex flex-wrap items-center justify-between gap-2 px-3 py-2">
      <div className="flex flex-col">
        <span className="text-sm">
          {s.cardName} · vence el {formatDay(s.dueDate)}
        </span>
        <span className="text-xs text-muted-foreground">
          {s.entryId
            ? "Pago registrado"
            : s.paid
            ? s.paidByLiability
              ? "Pagado (hay un pago registrado en la cuenta de la tarjeta)"
              : "Pagado"
            : overdue
              ? "Ya venció: se asume pagado"
              : "Pendiente: se proyecta el día del vencimiento"}
        </span>
        {error && <span className="text-xs text-destructive">{error}</span>}
      </div>
      <div className="flex items-center gap-3">
        <span className={`text-sm tabular-nums ${s.paid ? "text-muted-foreground line-through" : ""}`}>
          {formatCurrency(-s.amount)}
        </span>
        {!s.paid && (
          <Link
            href={`/card-expenses?year=${s.year}&month=${s.month}`}
            className="text-xs text-muted-foreground underline-offset-4 hover:underline"
          >
            Registrar pago
          </Link>
        )}
        {!s.paidByLiability && !s.entryId && (
          <Button variant={s.paid ? "ghost" : "outline"} size="sm" disabled={isPending} onClick={toggle}>
            {s.paid ? (
              "Desmarcar"
            ) : (
              <>
                <Check className="h-4 w-4" />
                Marcar pagado
              </>
            )}
          </Button>
        )}
      </div>
    </div>
  );
}
