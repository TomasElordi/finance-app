"use client";

import { useState, useTransition } from "react";
import { Copy, Trash2 } from "lucide-react";
import AlertConfirm from "@/src/shared/components/alert-confirm";
import { Button } from "@/src/shared/components/ui/button";
import { deleteCashflowEventAction, replicateCashflowEventsAction } from "../actions/event-actions";
import { CashflowEvent } from "../types/cashflow";

export function DeleteEventButton({ event }: { event: CashflowEvent }) {
  const [open, setOpen] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [isPending, startTransition] = useTransition();

  function run() {
    setOpen(false);
    startTransition(async () => {
      const result = await deleteCashflowEventAction(event.id);
      setError(result.status === "error" ? result.message : null);
    });
  }

  return (
    <>
      <AlertConfirm
        title={`¿Borrar "${event.title}"?`}
        description={event.confirmed ? "El asiento que generó se mantiene." : "Deja de proyectarse en el flujo de caja."}
        confirmText="Borrar"
        open={open}
        onConfirm={run}
        onCancel={() => setOpen(false)}
      />
      <span title={error ?? "Borrar"}>
        <Button variant="ghost" size="icon-sm" aria-label={`Borrar ${event.title}`} disabled={isPending} onClick={() => setOpen(true)}>
          <Trash2 className="h-4 w-4" />
        </Button>
      </span>
    </>
  );
}

export function ReplicateEventsButton({ year, month }: { year: number; month: number }) {
  const [error, setError] = useState<string | null>(null);
  const [isPending, startTransition] = useTransition();

  function run() {
    setError(null);
    startTransition(async () => {
      const result = await replicateCashflowEventsAction(year, month);
      if (result.status === "error") setError(result.message);
    });
  }

  return (
    <div className="flex flex-col items-end gap-1">
      <Button variant="outline" size="sm" disabled={isPending} onClick={run}>
        <Copy className="mr-2 h-4 w-4" />
        Copiar los que se repiten
      </Button>
      {error && <p className="text-xs text-destructive">{error}</p>}
    </div>
  );
}
