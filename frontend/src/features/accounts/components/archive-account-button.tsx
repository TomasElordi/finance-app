"use client";

import { useState, useTransition } from "react";
import { Archive, ArchiveRestore } from "lucide-react";
import { archiveAccount, unarchiveAccount } from "@/src/features/accounts/actions/account-actions";
import { Account } from "../types/account";
import { Button } from "@/src/shared/components/ui/button";

// Only an account with a zero balance can be archived; the API also rejects one that a
// running card purchase uses, and its message shows in the tooltip.
export default function ArchiveAccountButton({ account }: { account: Pick<Account, "id" | "name" | "balance" | "archived"> }) {
  const [error, setError] = useState<string | null>(null);
  const [isPending, startTransition] = useTransition();
  const { archived } = account;
  const blocked = !archived && account.balance !== 0;
  const label = archived ? `Desarchivar la cuenta ${account.name}` : `Archivar la cuenta ${account.name}`;
  const title =
    error ??
    (blocked ? "Solo se puede archivar una cuenta con saldo 0" : archived ? "Desarchivar" : "Archivar");

  function run() {
    startTransition(async () => {
      const result = await (archived ? unarchiveAccount(account.id) : archiveAccount(account.id));
      setError(result.status === "error" ? result.message : null);
    });
  }

  return (
    <span title={title}>
      <Button variant="ghost" size="icon-sm" aria-label={label} disabled={isPending || blocked} onClick={run}>
        {archived ? <ArchiveRestore className="h-4 w-4" /> : <Archive className="h-4 w-4" />}
      </Button>
    </span>
  );
}
