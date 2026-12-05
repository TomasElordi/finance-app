import { Account, AccountGroup } from "../types/account";
import { groupAccountsByRubro } from "../utils/group-accounts";
import { getNatureColor, getNatureLabel } from "../utils/nature";
import RubroCard from "./rubro-card";

// `accounts` are the active ones; `groups` count archived accounts too.
export default function AccountList({ accounts, groups }: { accounts: Account[]; groups: AccountGroup[] }) {
  const rubros = groupAccountsByRubro(accounts, groups);
  const accountCount = new Map(groups.map((g) => [g.id, g.accountCount]));
  const natures = [...new Set(rubros.map((r) => r.nature))];

  return (
    <div className="flex flex-col gap-6">
      {natures.map((nature) => {
        const sameNature = rubros.filter((r) => r.nature === nature);
        return (
          <section key={nature} className="flex flex-col gap-2">
            <span className={`text-xs font-medium px-2 py-0.5 rounded-full w-fit ${getNatureColor(nature)}`}>
              {getNatureLabel(nature)}
            </span>
            <div className="grid gap-3 md:grid-cols-2">
              {sameNature.map((rubro) => (
                <RubroCard
                  key={rubro.id}
                  rubro={rubro}
                  sameNature={sameNature}
                  accountCount={accountCount.get(rubro.id) ?? rubro.accounts.length}
                />
              ))}
            </div>
          </section>
        );
      })}
    </div>
  );
}
