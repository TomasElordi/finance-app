"use client";

import { useState } from "react";
import { Check } from "lucide-react";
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
import { confirmCashflowEventAction } from "../actions/event-actions";
import { CashflowEvent } from "../types/cashflow";

// Books a pending event as a journal entry once the money actually moved.
export default function ConfirmEventSheet({ event, counterpartAccounts }: { event: CashflowEvent; counterpartAccounts: Account[] }) {
  const { open, setOpen, formAction, pending, error } = useSheetAction(confirmCashflowEventAction);
  const [counterpart, setCounterpart] = useState(event.counterpartAccountId ?? "");

  return (
    <Sheet open={open} onOpenChange={setOpen}>
      <SheetTrigger asChild>
        <Button variant="ghost" size="icon-sm" aria-label={`Confirmar ${event.title}`} title="Confirmar movimiento">
          <Check className="h-4 w-4" />
        </Button>
      </SheetTrigger>
      <SheetContent>
        <SheetHeader>
          <SheetTitle>Confirmar movimiento</SheetTitle>
        </SheetHeader>
        <form action={formAction} className="flex flex-col gap-4 p-4">
          <p className="text-sm text-muted-foreground">
            Se registra el asiento &quot;{event.title}&quot; por {formatCurrency(event.amount)}{" "}
            {event.type === "Inflow" ? "a" : "desde"} {event.accountName}, y el evento deja de proyectarse. Si después
            borrás el asiento, el evento vuelve a quedar pendiente.
          </p>
          <input type="hidden" name="id" value={event.id} />
          <Field>
            <FieldLabel htmlFor={`confirm-date-${event.id}`}>Fecha del asiento</FieldLabel>
            <Input id={`confirm-date-${event.id}`} name="date" type="date" defaultValue={event.date} required />
          </Field>
          <Field>
            <FieldLabel>Contrapartida</FieldLabel>
            <input type="hidden" name="counterpartAccountId" value={counterpart} />
            <Select value={counterpart} onValueChange={setCounterpart}>
              <SelectTrigger className="w-full">
                <SelectValue placeholder="Elegí una cuenta" />
              </SelectTrigger>
              <SelectContent>
                <AccountSelectItems accounts={counterpartAccounts} selected={event.counterpartAccountId ?? undefined} />
              </SelectContent>
            </Select>
          </Field>
          {error && <FieldDescription className="text-destructive">{error}</FieldDescription>}
          <Separator />
          <Button type="submit" disabled={pending}>
            {pending ? "Registrando..." : "Registrar asiento"}
          </Button>
        </form>
      </SheetContent>
    </Sheet>
  );
}
