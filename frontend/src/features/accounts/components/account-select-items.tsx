import { Account } from "../types/account";
import { groupAccountsByRubro } from "../utils/group-accounts";
import { SelectGroup, SelectItem, SelectLabel } from "@/src/shared/components/ui/select";

// The accounts a select offers: the active ones, plus the archived one already selected (an
// entry or purchase being edited), so the form doesn't show it empty.
export function selectableAccounts(accounts: Account[], selected?: string): Account[] {
  return accounts.filter((a) => !a.archived || a.id === selected);
}

// The options of an account select, grouped by rubro. Rubros are headings, not options:
// entries always go to an account. Archived accounts take nothing new, so the selected one
// shows disabled.
export default function AccountSelectItems({ accounts, selected }: { accounts: Account[]; selected?: string }) {
  return groupAccountsByRubro(selectableAccounts(accounts, selected)).map((rubro) => (
    <SelectGroup key={rubro.id}>
      <SelectLabel>{rubro.name}</SelectLabel>
      {rubro.accounts.map((a) => (
        <SelectItem key={a.id} value={a.id} disabled={a.archived}>
          {a.archived ? `${a.name} (archivada)` : a.name}
        </SelectItem>
      ))}
    </SelectGroup>
  ));
}
