import { Account, AccountGroup } from "@/src/features/accounts/types/account";
import CreateAccountSheet from "./create-account-sheet";
import CreateRubroSheet from "./create-rubro-sheet";
import AccountsEmptyState from "./accounts-empty-state";
import AccountList from "./account-list";

export default function AccountsView({ accounts, groups }: { accounts: Account[]; groups: AccountGroup[] }) {
  return (
    <div className="p-6 flex flex-col gap-6">
      <div className="flex items-center justify-between gap-3">
        <h1 className="text-2xl font-semibold">Cuentas</h1>
        <div className="flex items-center gap-2">
          <CreateRubroSheet />
          <CreateAccountSheet groups={groups} />
        </div>
      </div>

      {groups.length === 0 ? (
        <AccountsEmptyState />
      ) : (
        <AccountList accounts={accounts} groups={groups} />
      )}
    </div>
  );
}
