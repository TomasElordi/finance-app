"use client";

import { useState } from "react";
import { Pencil, Plus } from "lucide-react";
import { Account } from "@/src/features/accounts/types/account";
import AccountSelectItems from "@/src/features/accounts/components/account-select-items";
import { useSheetAction } from "@/src/features/accounts/components/use-sheet-action";
import { Sheet, SheetContent, SheetHeader, SheetTitle, SheetTrigger } from "@/src/shared/components/ui/sheet";
import { Button } from "@/src/shared/components/ui/button";
import { Input } from "@/src/shared/components/ui/input";
import { Field, FieldDescription, FieldLabel } from "@/src/shared/components/ui/field";
import { Separator } from "@/src/shared/components/ui/separator";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/src/shared/components/ui/select";
import { saveCashflowEventAction } from "../actions/event-actions";
import { CashflowEvent } from "../types/cashflow";

const NONE = "none";

interface EventSheetProps {
  cashAccounts: Account[];
  counterpartAccounts: Account[];
  // A date in the month being viewed, for a new event.
  defaultDate: string;
  // Editing it when given.
  event?: CashflowEvent;
}

export default function EventSheet({ cashAccounts, counterpartAccounts, defaultDate, event }: EventSheetProps) {
  const { open, setOpen, formAction, pending, error } = useSheetAction(saveCashflowEventAction);
  const [counterpart, setCounterpart] = useState(event?.counterpartAccountId ?? NONE);

  return (
    <Sheet open={open} onOpenChange={setOpen}>
      <SheetTrigger asChild>
        {event ? (
          <Button variant="ghost" size="icon-sm" aria-label={`Editar ${event.title}`}>
            <Pencil className="h-4 w-4" />
          </Button>
        ) : (
          <Button size="sm">
            <Plus className="mr-2 h-4 w-4" />
            Evento puntual
          </Button>
        )}
      </SheetTrigger>
      <SheetContent className="overflow-y-auto">
        <SheetHeader>
          <SheetTitle>{event ? "Editar evento" : "Nuevo evento puntual"}</SheetTitle>
        </SheetHeader>
        <form action={formAction} className="flex flex-col gap-4 p-4">
          <p className="text-sm text-muted-foreground">
            Plata que va a entrar o salir de Disponibilidades y que el presupuesto no cubre: sueldo, aguinaldo, una
            devolución, la cuota de un préstamo.
          </p>
          {event && <input type="hidden" name="id" value={event.id} />}
          <Field>
            <FieldLabel htmlFor="event-title">Título</FieldLabel>
            <Input id="event-title" name="title" defaultValue={event?.title} placeholder="Ej: Aguinaldo" required maxLength={200} />
          </Field>
          <div className="grid grid-cols-2 gap-3">
            <Field>
              <FieldLabel>Tipo</FieldLabel>
              <Select name="type" defaultValue={event?.type ?? "Inflow"}>
                <SelectTrigger className="w-full">
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  <SelectItem value="Inflow">Entra</SelectItem>
                  <SelectItem value="Outflow">Sale</SelectItem>
                </SelectContent>
              </Select>
            </Field>
            <Field>
              <FieldLabel htmlFor="event-date">Fecha</FieldLabel>
              <Input id="event-date" name="date" type="date" defaultValue={event?.date ?? defaultDate} required />
            </Field>
          </div>
          <Field>
            <FieldLabel htmlFor="event-amount">Monto</FieldLabel>
            <Input id="event-amount" name="amount" type="number" step="0.01" min="0.01" defaultValue={event?.amount} required />
          </Field>
          <Field>
            <FieldLabel>Cuenta de Disponibilidades</FieldLabel>
            <Select name="accountId" defaultValue={event?.accountId ?? cashAccounts[0]?.id}>
              <SelectTrigger className="w-full">
                <SelectValue placeholder="Elegí una cuenta" />
              </SelectTrigger>
              <SelectContent>
                <AccountSelectItems accounts={cashAccounts} selected={event?.accountId} />
              </SelectContent>
            </Select>
          </Field>
          <Field>
            <FieldLabel>Contrapartida (opcional)</FieldLabel>
            <input type="hidden" name="counterpartAccountId" value={counterpart === NONE ? "" : counterpart} />
            <Select value={counterpart} onValueChange={setCounterpart}>
              <SelectTrigger className="w-full">
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value={NONE}>Sin definir</SelectItem>
                <AccountSelectItems accounts={counterpartAccounts} selected={event?.counterpartAccountId ?? undefined} />
              </SelectContent>
            </Select>
            <FieldDescription>
              La cuenta del otro lado del asiento (Sueldo, un deudor, un préstamo). Hace falta para confirmarlo. Si es un
              gasto presupuestado, se descuenta de ese presupuesto.
            </FieldDescription>
          </Field>
          <label className="flex items-center gap-2 text-sm">
            <input type="checkbox" name="repeats" defaultChecked={event?.repeats} className="size-4" />
            Se repite todos los meses (por ejemplo el sueldo)
          </label>
          {error && <FieldDescription className="text-destructive">{error}</FieldDescription>}
          <Separator />
          <Button type="submit" disabled={pending}>
            {pending ? "Guardando..." : "Guardar"}
          </Button>
        </form>
      </SheetContent>
    </Sheet>
  );
}
