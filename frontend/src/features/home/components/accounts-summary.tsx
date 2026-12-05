import { Account } from "@/src/features/accounts/types/account";
import { formatCurrency } from "@/src/features/accounts/utils/format";
import { getNatureLabel, getNatureColor } from "@/src/features/accounts/utils/nature";
import { groupAccountsByRubro, RubroWithAccounts } from "@/src/features/accounts/utils/group-accounts";
import { cn } from "@/src/shared/lib/utils";

interface AccountsSummaryProps {
  accounts: Account[];
}

// A rubro alone with an account of its own name (as the migration left every account)
// reads as a plain account.
const isSingle = (rubro: RubroWithAccounts) =>
  rubro.accounts.length === 1 && rubro.accounts[0].name === rubro.name;

export default function AccountsSummary({ accounts }: AccountsSummaryProps) {
  const rubros = groupAccountsByRubro(accounts);
  const natures = [...new Set(rubros.map((r) => r.nature))];

  return (
    <div className="flex flex-col gap-3">
      <h2 className="text-sm font-semibold text-muted-foreground uppercase tracking-wide">
        Cuentas
      </h2>
      <div className="flex flex-col gap-4">
        {natures.map((nature) => (
          <div key={nature} className="flex flex-col gap-1.5">
            <span
              className={cn(
                "text-xs font-medium px-2 py-0.5 rounded-full w-fit",
                getNatureColor(nature),
              )}
            >
              {getNatureLabel(nature)}
            </span>
            <div className="flex flex-col gap-1">
              {rubros
                .filter((r) => r.nature === nature)
                .map((rubro) => (
                  <div key={rubro.id} className="flex flex-col rounded-md border px-3 py-2 text-sm">
                    <div className="flex items-center justify-between">
                      <span className={isSingle(rubro) ? "text-muted-foreground" : "font-medium"}>
                        {rubro.name}
                      </span>
                      <span className="font-medium tabular-nums">{formatCurrency(rubro.balance)}</span>
                    </div>
                    {!isSingle(rubro) &&
                      rubro.accounts.map((account) => (
                        <div
                          key={account.id}
                          className="flex items-center justify-between pl-3 pt-1 text-xs text-muted-foreground"
                        >
                          <span>{account.name}</span>
                          <span className="tabular-nums">{formatCurrency(account.balance)}</span>
                        </div>
                      ))}
                  </div>
                ))}
            </div>
          </div>
        ))}
      </div>
    </div>
  );
}
