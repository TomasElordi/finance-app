"use client";

import { useState, useTransition } from "react";
import { Account, AccountGroup } from "@/src/features/accounts/types/account";
import { formatCurrency } from "@/src/features/accounts/utils/format";
import { Budget } from "../types/budget";
import { upsertBudgetsAction } from "../actions/upsert-budgets";
import { deleteBudgetAction } from "../actions/delete-budget";
import { setExpectedDayAction } from "@/src/features/cashflow/actions/settings-actions";
import {
  Sheet,
  SheetContent,
  SheetHeader,
  SheetTitle,
  SheetTrigger,
} from "@/src/shared/components/ui/sheet";
import { Button } from "@/src/shared/components/ui/button";
import { Input } from "@/src/shared/components/ui/input";
import { Separator } from "@/src/shared/components/ui/separator";
import { Pencil, Plus } from "lucide-react";

interface BudgetSheetProps {
  groups: AccountGroup[];
  accounts: Account[];
  budgets: Budget[];
  year: number;
  month: number;
  hasExistingBudgets: boolean;
}

export default function BudgetSheet({
  groups,
  accounts,
  budgets,
  year,
  month,
  hasExistingBudgets,
}: BudgetSheetProps) {
  // Budgets are per expense account; a rubro's budget is the sum of its accounts'. Archived
  // accounts and rubros take no budgets; the months where they had one still show it.
  const expenseAccounts = accounts.filter((a) => a.nature === "Expense" && !a.archived);
  const sections = groups
    .filter((g) => g.nature === "Expense" && !g.archived)
    .sort((a, b) => a.name.localeCompare(b.name, "es"))
    .map((rubro) => ({
      rubro,
      accounts: expenseAccounts
        .filter((a) => a.groupId === rubro.id)
        .sort((a, b) => a.name.localeCompare(b.name, "es")),
    }))
    .filter((s) => s.accounts.length > 0);

  function amountsFromBudgets() {
    return Object.fromEntries(
      expenseAccounts.map((a) => {
        const existing = budgets.find((b) => b.accountId === a.id);
        return [a.id, existing ? String(existing.amount) : ""];
      }),
    );
  }

  // The day of the month each account is usually paid, for the cash flow. It belongs to the
  // account, not to the month.
  function daysFromAccounts() {
    return Object.fromEntries(expenseAccounts.map((a) => [a.id, a.expectedDay?.toString() ?? ""]));
  }

  const [open, setOpen] = useState(false);
  const [days, setDays] = useState<Record<string, string>>(daysFromAccounts);
  const [amounts, setAmounts] = useState<Record<string, string>>(amountsFromBudgets);
  const [isPending, startTransition] = useTransition();
  const [error, setError] = useState<string | null>(null);

  // Reload from props on open: the period or its budgets may have changed
  // (period selector, replicate) while this component stayed mounted.
  function handleOpenChange(next: boolean) {
    if (next) {
      setAmounts(amountsFromBudgets());
      setDays(daysFromAccounts());
      setError(null);
    }
    setOpen(next);
  }

  function isFilled(value: string | undefined) {
    return value !== undefined && value !== "" && Number(value) >= 0;
  }

  function rubroTotal(rubroAccounts: Account[]) {
    return rubroAccounts.reduce(
      (sum, a) => sum + (isFilled(amounts[a.id]) ? Number(amounts[a.id]) : 0),
      0,
    );
  }

  function handleSave() {
    setError(null);

    const items = expenseAccounts
      .filter((a) => isFilled(amounts[a.id]))
      .map((a) => ({
        accountId: a.id,
        year,
        month,
        amount: Number(amounts[a.id]),
      }));
    // Clearing an account's amount removes its budget for the month.
    const cleared = budgets.filter(
      (b) => expenseAccounts.some((a) => a.id === b.accountId) && amounts[b.accountId] === "",
    );

    const changedDays = expenseAccounts.filter(
      (a) => (a.expectedDay?.toString() ?? "") !== (days[a.id] ?? "").trim(),
    );

    if (items.length === 0 && cleared.length === 0 && changedDays.length === 0) return;

    startTransition(async () => {
      if (items.length > 0) {
        const result = await upsertBudgetsAction(items);
        if (result.status === "error") {
          setError(result.message);
          return;
        }
      }
      for (const account of changedDays) {
        const result = await setExpectedDayAction(account.id, days[account.id] ?? "");
        if (result.status === "error") {
          setError(`${account.name}: ${result.message}`);
          return;
        }
      }
      try {
        for (const budget of cleared) await deleteBudgetAction(budget.id);
      } catch {
        setError("No se pudo quitar el presupuesto de alguna cuenta.");
        return;
      }
      setOpen(false);
    });
  }

  return (
    <Sheet open={open} onOpenChange={handleOpenChange}>
      <SheetTrigger asChild>
        {hasExistingBudgets ? (
          <Button variant="outline" size="sm">
            <Pencil className="h-4 w-4 mr-2" />
            Editar presupuesto
          </Button>
        ) : (
          <Button size="sm">
            <Plus className="h-4 w-4 mr-2" />
            Definir presupuesto
          </Button>
        )}
      </SheetTrigger>
      <SheetContent className="overflow-y-auto">
        <SheetHeader>
          <SheetTitle>Presupuesto mensual</SheetTitle>
        </SheetHeader>
        <div className="flex flex-col gap-3 p-4">
          {sections.length > 0 && (
            <p className="text-sm text-muted-foreground">
              El día es cuándo se suele pagar cada cuenta: el flujo de caja proyecta ahí lo que queda del
              presupuesto. Vale para todos los meses; vacío, lo reparte en el resto del mes.
            </p>
          )}
          {sections.length === 0 ? (
            <p className="text-sm text-muted-foreground">
              No tenés cuentas de gastos. Creá una desde la sección Cuentas.
            </p>
          ) : (
            <>
              {sections.map(({ rubro, accounts: rubroAccounts }) => (
                <div key={rubro.id} className="flex flex-col gap-2 rounded-lg border bg-card p-3">
                  <div className="flex items-center justify-between gap-4">
                    <span className="text-sm font-semibold">{rubro.name}</span>
                    <span className="text-sm tabular-nums text-muted-foreground">
                      {formatCurrency(rubroTotal(rubroAccounts))}
                    </span>
                  </div>
                  <div className="flex items-center gap-4 pl-3 text-xs text-muted-foreground">
                    <span className="flex-1" />
                    <span className="w-16 text-center" title="Día del mes en que se suele pagar, para el flujo de caja">
                      Día
                    </span>
                    <span className="w-32 text-right">Monto</span>
                  </div>
                  {rubroAccounts.map((account) => (
                    <div key={account.id} className="flex items-center gap-4 pl-3">
                      <label htmlFor={`budget-${account.id}`} className="flex-1 text-sm">
                        {account.name}
                      </label>
                      <Input
                        aria-label={`Día de pago de ${account.name}`}
                        type="number"
                        min="1"
                        max="31"
                        step="1"
                        placeholder="—"
                        className="w-16 text-center tabular-nums"
                        value={days[account.id] ?? ""}
                        onChange={(e) =>
                          setDays((prev) => ({ ...prev, [account.id]: e.target.value }))
                        }
                      />
                      <Input
                        id={`budget-${account.id}`}
                        type="number"
                        min="0"
                        step="0.01"
                        placeholder="0.00"
                        className="w-32 text-right tabular-nums"
                        value={amounts[account.id] ?? ""}
                        onChange={(e) =>
                          setAmounts((prev) => ({ ...prev, [account.id]: e.target.value }))
                        }
                      />
                    </div>
                  ))}
                </div>
              ))}

              {error && <p className="text-sm text-destructive">{error}</p>}

              <Separator />

              <Button onClick={handleSave} disabled={isPending}>
                {isPending ? "Guardando..." : "Guardar"}
              </Button>
            </>
          )}
        </div>
      </SheetContent>
    </Sheet>
  );
}
