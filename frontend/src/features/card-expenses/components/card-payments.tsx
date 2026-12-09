import { CheckCircle2 } from "lucide-react";
import { Account } from "@/src/features/accounts/types/account";
import { formatCurrency } from "@/src/features/accounts/utils/format";
import { formatDay } from "@/src/features/cashflow/utils/cashflow";
import { CardStatementPayment } from "../types/card-payment";
import RegisterPaymentSheet from "./register-payment-sheet";

// Each card's statement for the month, with its payment: registered as an entry, or pending.
export default function CardPayments({ payments, accounts }: { payments: CardStatementPayment[]; accounts: Account[] }) {
  const shown = payments.filter((p) => p.total !== 0 || p.paid);
  if (shown.length === 0) return null;

  return (
    <section className="flex flex-col gap-3">
      <h2 className="text-sm font-semibold text-muted-foreground">Pago del resumen</h2>
      <div className="flex flex-col divide-y rounded-lg border">
        {shown.map((p) => (
          <div key={p.cardId} className="flex flex-wrap items-center justify-between gap-2 px-3 py-2">
            <div className="flex flex-col">
              <span className="text-sm">
                {p.cardName} · vence el {formatDay(p.dueDate)}
              </span>
              <span className="text-xs text-muted-foreground">{status(p)}</span>
            </div>
            <div className="flex items-center gap-3">
              <span className="text-sm tabular-nums">{formatCurrency(p.total)}</span>
              {p.entryId ? (
                <CheckCircle2 className="h-4 w-4 text-emerald-600" aria-label="Pago registrado" />
              ) : (
                !p.paidByLiability && p.total > 0 && <RegisterPaymentSheet payment={p} accounts={accounts} />
              )}
            </div>
          </div>
        ))}
      </div>
    </section>
  );
}

function status(p: CardStatementPayment): string {
  if (p.entryId) return "Pago registrado: si borrás el asiento, vuelve a quedar pendiente";
  if (p.paidByLiability) return "Pagado (hay un pago registrado en la cuenta de la tarjeta)";
  if (p.paid) return "Marcado como pagado, sin asiento";
  if (p.total <= 0) return "Sin saldo a pagar";
  return "Pendiente";
}
