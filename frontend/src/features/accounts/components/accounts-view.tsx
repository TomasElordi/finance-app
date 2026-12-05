import { Account, AccountGroup } from "@/src/features/accounts/types/account";
import CreateAccountSheet from "./create-account-sheet";
import CreateRubroSheet from "./create-rubro-sheet";
import AccountsEmptyState from "./accounts-empty-state";
import AccountList from "./account-list";
import ArchivedRubros from "./archived-rubros";
import ArchivedAccounts from "./archived-accounts";

export default function AccountsView({ accounts, groups }: { accounts: Account[]; groups: AccountGroup[] }) {
  // Archived rubros take no accounts, so they're left out of the list and of the new account's rubros.
  const active = groups.filter((g) => !g.archived);
  const archived = groups.filter((g) => g.archived);
  // Archived accounts go in their own section, wherever their rubro is.
  const activeAccounts = accounts.filter((a) => !a.archived);
  const archivedAccounts = accounts.filter((a) => a.archived);

  return (
    <div className="p-6 flex flex-col gap-6">
      <div className="flex items-center justify-between gap-3">
        <h1 className="text-2xl font-semibold">Cuentas</h1>
        <div className="flex items-center gap-2">
          <CreateRubroSheet />
          <CreateAccountSheet groups={active} />
        </div>
      </div>

      {groups.length === 0 ? (
        <AccountsEmptyState />
      ) : (
        <AccountList accounts={activeAccounts} groups={active} />
      )}

      {archivedAccounts.length > 0 && <ArchivedAccounts accounts={archivedAccounts} />}
      {archived.length > 0 && <ArchivedRubros groups={archived} />}
    </div>
  );
}
