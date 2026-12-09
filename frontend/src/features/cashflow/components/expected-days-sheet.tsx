"use client";

import { useState, useTransition } from "react";
import { CalendarDays } from "lucide-react";
import { Account } from "@/src/features/accounts/types/account";
import { formatCurrency } from "@/src/features/accounts/utils/format";
import { Sheet, SheetContent, SheetHeader, SheetTitle, SheetTrigger } from "@/src/shared/components/ui/sheet";
import { Button } from "@/src/shared/components/ui/button";
import { Input } from "@/src/shared/components/ui/input";
import { Separator } from "@/src/shared/components/ui/separator";
import { setExpectedDayAction } from "../actions/settings-actions";

export interface BudgetedAccount {
  account: Account;
  // This month's budget
  amount: number;
}

// The day each budgeted expense account is usually paid. Empty spreads its budget over the month.
export default function ExpectedDaysSheet({ budgeted }: { budgeted: BudgetedAccount[] }) {
  const initial = () => Object.fromEntries(budgeted.map((b) => [b.account.id, b.account.expectedDay?.toString() ?? ""]));
  const [open, setOpen] = useState(false);
  const [days, setDays] = useState<Record<string, string>>(initial);
  const [error, setError] = useState<string | null>(null);
  const [isPending, startTransition] = useTransition();

  function handleOpenChange(next: boolean) {
    if (next) {
      setDays(initial());
      setError(null);
    }
    setOpen(next);
  }

  function save() {
    const changed = budgeted.filter((b) => (b.account.expectedDay?.toString() ?? "") !== (days[b.account.id] ?? "").trim());
    if (changed.length === 0) {
      setOpen(false);
      return;
    }
    setError(null);
    startTransition(async () => {
      for (const b of changed) {
        const result = await setExpectedDayAction(b.account.id, days[b.account.id] ?? "");
        if (result.status === "error") {
          setError(`${b.account.name}: ${result.message}`);
          return;
        }
      }
      setOpen(false);
    });
  }

  return (
    <Sheet open={open} onOpenChange={handleOpenChange}>
      <SheetTrigger asChild>
        <Button variant="outline" size="sm">
          <CalendarDays className="mr-2 h-4 w-4" />
          Días de pago
        </Button>
      </SheetTrigger>
      <SheetContent className="overflow-y-auto">
        <SheetHeader>
          <SheetTitle>Días de pago</SheetTitle>
        </SheetHeader>
        <div className="flex flex-col gap-4 p-4">
          <p className="text-sm text-muted-foreground">
            Para los gastos fijos (alquiler, servicios), el día del mes en que se pagan: lo que falta del presupuesto sale
            ese día. Dejalo vacío para los variables (súper, nafta): se reparten en los días que quedan del mes.
          </p>
          {budgeted.length === 0 ? (
            <p className="text-sm text-muted-foreground">No hay presupuesto cargado este mes.</p>
          ) : (
            <div className="flex flex-col divide-y rounded-lg border">
              {budgeted.map(({ account, amount }) => (
                <label key={account.id} className="flex items-center justify-between gap-3 px-3 py-2">
                  <span className="flex flex-col">
                    <span className="text-sm">{account.name}</span>
                    <span className="text-xs text-muted-foreground">{formatCurrency(amount)}</span>
                  </span>
                  <Input
                    aria-label={`Día de pago de ${account.name}`}
                    className="w-20 text-right"
                    type="number"
                    min={1}
                    max={31}
                    placeholder="—"
                    value={days[account.id] ?? ""}
                    onChange={(e) => setDays({ ...days, [account.id]: e.target.value })}
                  />
                </label>
              ))}
            </div>
          )}
          {error && <p className="text-sm text-destructive">{error}</p>}
          <Separator />
          <Button onClick={save} disabled={isPending || budgeted.length === 0}>
            {isPending ? "Guardando..." : "Guardar"}
          </Button>
        </div>
      </SheetContent>
    </Sheet>
  );
}
