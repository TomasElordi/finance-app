import { Account } from "../types/account";
import { accountLabel } from "../utils/group-accounts";
import { getNatureLabel, getNatureOrder } from "../utils/nature";
import ArchiveAccountButton from "./archive-account-button";

// Accounts the user no longer uses. They have a zero balance and keep their movements; here
// they can be unarchived (once their rubro isn't archived).
export default function ArchivedAccounts({ accounts }: { accounts: Account[] }) {
  const sorted = [...accounts].sort(
    (a, b) =>
      getNatureOrder(a.nature) - getNatureOrder(b.nature) || accountLabel(a).localeCompare(accountLabel(b), "es"),
  );

  return (
    <details className="rounded-lg border">
      <summary className="cursor-pointer px-4 py-3 text-sm font-medium text-muted-foreground">
        {`Cuentas archivadas (${accounts.length})`}
      </summary>
      <ul className="flex flex-col border-t px-1 py-1">
        {sorted.map((a) => (
          <li key={a.id} className="flex items-center justify-between gap-2 rounded-md px-3 py-2">
            <span className="text-sm">
              {accountLabel(a)}
              <span className="ml-2 text-xs text-muted-foreground">{getNatureLabel(a.nature)}</span>
            </span>
            <ArchiveAccountButton account={a} />
          </li>
        ))}
      </ul>
    </details>
  );
}
