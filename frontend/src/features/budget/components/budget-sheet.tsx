"use client";

import { useState, useTransition } from "react";
import { AccountGroup } from "@/src/features/accounts/types/account";
import { Budget } from "../types/budget";
import { upsertBudgetsAction } from "../actions/upsert-budgets";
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
  budgets: Budget[];
  year: number;
  month: number;
  hasExistingBudgets: boolean;
}

export default function BudgetSheet({
  groups,
  budgets,
  year,
  month,
  hasExistingBudgets,
}: BudgetSheetProps) {
  // Budgets are per expense rubro: each covers the spending of all its accounts. Archived rubros
  // take no budgets; the months where they had one still show it in the summary.
  const expenseRubros = groups
    .filter((g) => g.nature === "Expense" && !g.archived)
    .sort((a, b) => a.name.localeCompare(b.name, "es"));

  function amountsFromBudgets() {
    return Object.fromEntries(
      expenseRubros.map((a) => {
        const existing = budgets.find((b) => b.groupId === a.id);
        return [a.id, existing ? String(existing.amount) : ""];
      }),
    );
  }

  const [open, setOpen] = useState(false);
  const [amounts, setAmounts] = useState<Record<string, string>>(amountsFromBudgets);
  const [isPending, startTransition] = useTransition();
  const [error, setError] = useState<string | null>(null);

  // Reload from props on open: the period or its budgets may have changed
  // (period selector, replicate) while this component stayed mounted.
  function handleOpenChange(next: boolean) {
    if (next) {
      setAmounts(amountsFromBudgets());
      setError(null);
    }
    setOpen(next);
  }

  function handleSave() {
    setError(null);

    const items = expenseRubros
      .filter((a) => amounts[a.id] !== "" && Number(amounts[a.id]) >= 0)
      .map((a) => ({
        groupId: a.id,
        year,
        month,
        amount: Number(amounts[a.id]),
      }));

    if (items.length === 0) return;

    startTransition(async () => {
      const result = await upsertBudgetsAction(items);
      if (result.status === "error") {
        setError(result.message);
      } else {
        setOpen(false);
      }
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
          {expenseRubros.length === 0 ? (
            <p className="text-sm text-muted-foreground">
              No tenés rubros de gastos. Creá uno desde la sección Cuentas.
            </p>
          ) : (
            <>
              {expenseRubros.map((rubro) => (
                <div
                  key={rubro.id}
                  className="flex items-center gap-4 rounded-lg border bg-card px-4 py-3"
                >
                  <span className="flex-1 text-sm font-medium">{rubro.name}</span>
                  <Input
                    type="number"
                    min="0"
                    step="0.01"
                    placeholder="0.00"
                    className="w-32 text-right tabular-nums"
                    value={amounts[rubro.id]}
                    onChange={(e) =>
                      setAmounts((prev) => ({ ...prev, [rubro.id]: e.target.value }))
                    }
                  />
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
