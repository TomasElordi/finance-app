import { Account } from "../types/account";
import { groupAccountsByRubro } from "../utils/group-accounts";
import { SelectGroup, SelectItem, SelectLabel } from "@/src/shared/components/ui/select";

// The options of an account select, grouped by rubro. Rubros are headings, not options:
// entries always go to an account.
export default function AccountSelectItems({ accounts }: { accounts: Account[] }) {
  return groupAccountsByRubro(accounts).map((rubro) => (
    <SelectGroup key={rubro.id}>
      <SelectLabel>{rubro.name}</SelectLabel>
      {rubro.accounts.map((a) => (
        <SelectItem key={a.id} value={a.id}>
          {a.name}
        </SelectItem>
      ))}
    </SelectGroup>
  ));
}
