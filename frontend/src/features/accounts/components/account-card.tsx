import { Account } from "@/src/features/accounts/types/account";
import { RubroWithAccounts } from "../utils/group-accounts";
import { formatCurrency } from "../utils/format";
import DeleteAccountForm from "./delete-account-form";
import EditAccountSheet from "./edit-account-sheet";
import ArchiveAccountButton from "./archive-account-button";

export default function AccountCard({ account, rubros }: { account: Account; rubros: RubroWithAccounts[] }) {
  return (
    <div className="flex items-center justify-between rounded-md px-3 py-2 hover:bg-muted/30 transition-colors">
      <span className="text-sm">{account.name}</span>
      <div className="flex items-center gap-1">
        <span className="mr-2 text-sm tabular-nums">{formatCurrency(account.balance)}</span>
        <EditAccountSheet account={account} rubros={rubros} />
        <ArchiveAccountButton account={account} />
        <DeleteAccountForm id={account.id} />
      </div>
    </div>
  );
}
