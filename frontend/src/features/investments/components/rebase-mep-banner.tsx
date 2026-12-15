"use client";

import { useState, useTransition } from "react";
import { RefreshCw } from "lucide-react";
import { Button } from "@/src/shared/components/ui/button";
import {
  AlertDialog,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
} from "@/src/shared/components/ui/alert-dialog";
import { rebaseToMepAction } from "../actions/investment-actions";

// Shown while the portfolio's history is still in CCL dollars (usesMepRate false). Once it
// runs, the portfolio comes back with usesMepRate true and the banner goes away.
export default function RebaseMepBanner() {
  const [confirmOpen, setConfirmOpen] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [isPending, startTransition] = useTransition();

  function run() {
    setConfirmOpen(false);
    startTransition(async () => {
      const result = await rebaseToMepAction();
      setError(result.status === "error" ? result.message : null);
    });
  }

  return (
    <div className="flex flex-wrap items-center justify-between gap-3 rounded-lg border border-sky-300 bg-sky-50 px-4 py-3 text-sm text-sky-900 dark:border-sky-900 dark:bg-sky-950/40 dark:text-sky-200">
      <div className="flex flex-col gap-1">
        <span>
          Ahora las inversiones se valúan al dólar MEP, pero tu PPC, tus cobros y el historial todavía
          están calculados con el CCL.
        </span>
        {error && <span className="text-destructive">{error}</span>}
      </div>
      <AlertDialog open={confirmOpen} onOpenChange={setConfirmOpen}>
        <AlertDialogContent>
          <AlertDialogHeader>
            <AlertDialogTitle>¿Recalcular con el dólar MEP?</AlertDialogTitle>
            <AlertDialogDescription>
              Se recalculan el PPC de cada compra y venta, los cobros en pesos y el historial con el dólar
              MEP de cada fecha. La posición inicial (la cargada antes de las operaciones) solo tiene el
              costo en dólares, así que se aproxima con la relación CCL/MEP de su fecha. Se hace una sola
              vez.
            </AlertDialogDescription>
          </AlertDialogHeader>
          <AlertDialogFooter>
            <AlertDialogCancel>Cancelar</AlertDialogCancel>
            <Button onClick={run}>Recalcular</Button>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>
      <Button variant="outline" size="sm" disabled={isPending} onClick={() => setConfirmOpen(true)}>
        <RefreshCw className={`h-4 w-4 ${isPending ? "animate-spin" : ""}`} />
        {isPending ? "Recalculando..." : "Recalcular con MEP"}
      </Button>
    </div>
  );
}
