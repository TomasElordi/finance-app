"use client";

import { useState, useTransition } from "react";
import { Archive, ArchiveRestore } from "lucide-react";
import { Button } from "@/src/shared/components/ui/button";
import { InvestmentHolding } from "../types/investment";
import { setHoldingArchivedAction } from "../actions/investment-actions";

// Archiving needs quantity 0 (the API enforces it too): the button says why when it can't.
export default function ArchiveHoldingButton({ holding }: { holding: InvestmentHolding }) {
  const [error, setError] = useState<string | null>(null);
  const [isPending, startTransition] = useTransition();
  const archiving = !holding.archived;
  const blocked = archiving && holding.quantity !== 0;
  const label = archiving ? `Archivar ${holding.ticker}` : `Desarchivar ${holding.ticker}`;
  const hint = blocked ? "Solo se puede archivar con cantidad 0" : archiving ? "Archivar" : "Desarchivar";

  function run() {
    startTransition(async () => {
      const result = await setHoldingArchivedAction(holding.id, archiving);
      setError(result.status === "error" ? result.message : null);
    });
  }

  return (
    // The wrapper keeps the tooltip working on a disabled button.
    <span title={error ?? hint}>
      <Button variant="ghost" size="icon-sm" aria-label={label} disabled={isPending || blocked} onClick={run}>
        {archiving ? <Archive className="h-4 w-4" /> : <ArchiveRestore className="h-4 w-4" />}
      </Button>
    </span>
  );
}
