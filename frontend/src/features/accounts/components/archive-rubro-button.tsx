"use client";

import { useState, useTransition } from "react";
import { Archive, ArchiveRestore } from "lucide-react";
import { setRubroArchivedAction } from "@/src/features/accounts/actions/rubro-actions";
import { Button } from "@/src/shared/components/ui/button";

// Only shown on rubros without active accounts: the API rejects archiving one with active accounts too.
export default function ArchiveRubroButton({ id, name, archived }: { id: string; name: string; archived: boolean }) {
  const [error, setError] = useState<string | null>(null);
  const [isPending, startTransition] = useTransition();
  const label = archived ? `Desarchivar el rubro ${name}` : `Archivar el rubro ${name}`;

  function run() {
    startTransition(async () => {
      const result = await setRubroArchivedAction(id, !archived);
      setError(result.status === "error" ? result.message : null);
    });
  }

  return (
    <span title={error ?? (archived ? "Desarchivar" : "Archivar")}>
      <Button variant="ghost" size="icon-sm" aria-label={label} disabled={isPending} onClick={run}>
        {archived ? <ArchiveRestore className="h-4 w-4" /> : <Archive className="h-4 w-4" />}
      </Button>
    </span>
  );
}
