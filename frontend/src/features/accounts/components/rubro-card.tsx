import { RubroWithAccounts } from "../utils/group-accounts";
import { formatCurrency } from "../utils/format";
import AccountCard from "./account-card";
import RenameRubroSheet from "./rename-rubro-sheet";
import MergeRubroSheet from "./merge-rubro-sheet";
import DeleteRubroForm from "./delete-rubro-form";
import ArchiveRubroButton from "./archive-rubro-button";
import CashRubroToggle from "./cash-rubro-toggle";

interface RubroCardProps {
  // With its active accounts only
  rubro: RubroWithAccounts;
  // Its accounts, archived ones included
  accountCount: number;
  // Every rubro of the same nature, this one included
  sameNature: RubroWithAccounts[];
}

export default function RubroCard({ rubro, sameNature, accountCount }: RubroCardProps) {
  return (
    <div className="flex flex-col rounded-lg border bg-card">
      <div className="flex items-center justify-between gap-2 border-b px-4 py-3">
        <span className="flex items-center gap-2 font-medium">
          {rubro.name}
          {rubro.nature === "Asset" && <CashRubroToggle id={rubro.id} name={rubro.name} isCash={rubro.isCash ?? false} />}
        </span>
        <div className="flex items-center gap-1">
          <span className="mr-2 text-sm font-semibold tabular-nums">{formatCurrency(rubro.balance)}</span>
          <RenameRubroSheet rubro={rubro} />
          <MergeRubroSheet rubro={rubro} targets={sameNature.filter((r) => r.id !== rubro.id)} />
          {/* Archived once every account is; deleted only when it has none at all. */}
          {rubro.accounts.length === 0 && <ArchiveRubroButton id={rubro.id} name={rubro.name} archived={false} />}
          {accountCount === 0 && <DeleteRubroForm id={rubro.id} name={rubro.name} />}
        </div>
      </div>
      <div className="flex flex-col px-1 py-1">
        {rubro.accounts.length === 0 ? (
          <p className="px-3 py-2 text-sm text-muted-foreground">
            {accountCount === 0 ? "Sin cuentas" : "Todas sus cuentas están archivadas"}
          </p>
        ) : (
          rubro.accounts.map((account) => <AccountCard key={account.id} account={account} rubros={sameNature} />)
        )}
      </div>
    </div>
  );
}
