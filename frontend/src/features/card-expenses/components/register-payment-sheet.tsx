"use client";

import { useState } from "react";
import { Banknote } from "lucide-react";
import { Account } from "@/src/features/accounts/types/account";
import AccountSelectItems from "@/src/features/accounts/components/account-select-items";
import { useSheetAction } from "@/src/features/accounts/components/use-sheet-action";
import { formatCurrency } from "@/src/features/accounts/utils/format";
import { Sheet, SheetContent, SheetHeader, SheetTitle, SheetTrigger } from "@/src/shared/components/ui/sheet";
import { Button } from "@/src/shared/components/ui/button";
import { Input } from "@/src/shared/components/ui/input";
import { Field, FieldDescription, FieldLabel } from "@/src/shared/components/ui/field";
import { Separator } from "@/src/shared/components/ui/separator";
import { Select, SelectContent, SelectTrigger, SelectValue } from "@/src/shared/components/ui/select";
import { registerCardPaymentAction } from "../actions/register-card-payment";
import { CardStatementPayment } from "../types/card-payment";

// Books the payment of a card's statement: the payment account pays the total, each expense
// account takes its items, and items without an account (or someone else's) go to the account
// picked for them.
export default function RegisterPaymentSheet({ payment: p, accounts }: { payment: CardStatementPayment; accounts: Account[] }) {
  const { open, setOpen, formAction, pending, error } = useSheetAction(registerCardPaymentAction);
  const [paymentAccount, setPaymentAccount] = useState(p.paymentAccountId);
  const [unassignedAccount, setUnassignedAccount] = useState(p.liabilityAccountId ?? "");
  const assets = accounts.filter((a) => a.nature === "Asset");
  const others = accounts.filter((a) => a.id !== paymentAccount);
  const paymentName = accounts.find((a) => a.id === paymentAccount)?.name ?? p.paymentAccountName;
  const unassignedName = accounts.find((a) => a.id === unassignedAccount)?.name;

  return (
    <Sheet open={open} onOpenChange={setOpen}>
      <SheetTrigger asChild>
        <Button variant="outline" size="sm">
          <Banknote className="h-4 w-4" />
          Registrar pago
        </Button>
      </SheetTrigger>
      <SheetContent className="overflow-y-auto">
        <SheetHeader>
          <SheetTitle>Registrar pago · {p.cardName}</SheetTitle>
        </SheetHeader>
        <form action={formAction} className="flex flex-col gap-4 p-4">
          <p className="text-sm text-muted-foreground">
            Se registra un asiento por el total del resumen, {formatCurrency(p.total)}, y el resumen queda pagado en el
            flujo de caja. Si después borrás el asiento, vuelve a quedar pendiente.
          </p>
          <input type="hidden" name="cardId" value={p.cardId} />
          <input type="hidden" name="year" value={p.year} />
          <input type="hidden" name="month" value={p.month} />
          <Field>
            <FieldLabel htmlFor={`pay-date-${p.cardId}`}>Fecha del pago</FieldLabel>
            <Input id={`pay-date-${p.cardId}`} name="date" type="date" defaultValue={p.dueDate} required />
          </Field>
          <Field>
            <FieldLabel>Se paga desde</FieldLabel>
            <input type="hidden" name="paymentAccountId" value={paymentAccount} />
            <Select value={paymentAccount} onValueChange={setPaymentAccount}>
              <SelectTrigger className="w-full">
                <SelectValue placeholder="Elegí una cuenta" />
              </SelectTrigger>
              <SelectContent>
                <AccountSelectItems accounts={assets} selected={p.paymentAccountId} />
              </SelectContent>
            </Select>
          </Field>
          {p.unassigned !== 0 && (
            <Field>
              <FieldLabel>Ítems sin cuenta o de otras personas ({formatCurrency(p.unassigned)})</FieldLabel>
              <input type="hidden" name="unassignedAccountId" value={unassignedAccount} />
              <Select value={unassignedAccount} onValueChange={setUnassignedAccount}>
                <SelectTrigger className="w-full">
                  <SelectValue placeholder="Elegí una cuenta" />
                </SelectTrigger>
                <SelectContent>
                  <AccountSelectItems accounts={others} selected={p.liabilityAccountId ?? undefined} />
                </SelectContent>
              </Select>
              <FieldDescription>Por ejemplo, la cuenta de pasivo de la tarjeta o una cuenta de deudores.</FieldDescription>
            </Field>
          )}
          <Separator />
          <div className="flex flex-col gap-1 text-sm">
            <span className="text-xs font-semibold text-muted-foreground">Asiento</span>
            {p.lines.map((l) => (
              <Line key={l.accountId} name={l.accountName} amount={l.amount} />
            ))}
            {p.unassigned !== 0 && <Line name={unassignedName ?? "Cuenta a elegir"} amount={p.unassigned} />}
            <Line name={paymentName} amount={-p.total} />
          </div>
          {error && <FieldDescription className="text-destructive">{error}</FieldDescription>}
          <Button type="submit" disabled={pending}>
            {pending ? "Registrando..." : "Registrar pago"}
          </Button>
        </form>
      </SheetContent>
    </Sheet>
  );
}

// Positive amounts go to the debit, negative ones to the credit.
function Line({ name, amount }: { name: string; amount: number }) {
  return (
    <div className="grid grid-cols-[1fr_auto_auto] gap-3">
      <span className={amount < 0 ? "pl-4" : ""}>{name}</span>
      <span className="w-28 text-right tabular-nums">{amount > 0 ? formatCurrency(amount) : ""}</span>
      <span className="w-28 text-right tabular-nums">{amount < 0 ? formatCurrency(-amount) : ""}</span>
    </div>
  );
}
