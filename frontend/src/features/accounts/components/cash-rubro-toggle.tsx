"use client";

import { useState, useTransition } from "react";
import { setRubroCashAction } from "@/src/features/accounts/actions/rubro-actions";
import { cn } from "@/src/shared/lib/utils";

// Asset rubros: whether its accounts are Disponibilidades, the cash the cash flow follows.
export default function CashRubroToggle({ id, name, isCash }: { id: string; name: string; isCash: boolean }) {
  const [error, setError] = useState<string | null>(null);
  const [isPending, startTransition] = useTransition();

  function run() {
    startTransition(async () => {
      const result = await setRubroCashAction(id, !isCash);
      setError(result.status === "error" ? result.message : null);
    });
  }

  return (
    <button
      type="button"
      aria-pressed={isCash}
      aria-label={isCash ? `Quitar ${name} de Disponibilidades` : `Marcar ${name} como Disponibilidades`}
      title={error ?? (isCash ? "Es Disponibilidades: el flujo de caja sigue sus cuentas" : "Marcar como Disponibilidades para el flujo de caja")}
      disabled={isPending}
      onClick={run}
      className={cn(
        "rounded-full border px-2 py-0.5 text-xs font-normal transition-colors disabled:opacity-50",
        isCash
          ? "border-emerald-500/40 bg-emerald-500/10 text-emerald-700 dark:text-emerald-400"
          : "text-muted-foreground hover:bg-muted",
      )}
    >
      {isCash ? "Disponibilidades" : "+ Disponibilidades"}
    </button>
  );
}
