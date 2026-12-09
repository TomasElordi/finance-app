import { Account, AccountGroup } from "../types/account";
import { getNatureOrder } from "./nature";

export interface RubroWithAccounts {
  id: string;
  name: string;
  nature: string;
  balance: number;
  // Marked as Disponibilidades (only known when the rubros come from `groups`).
  isCash?: boolean;
  accounts: Account[];
}

const byName = (a: { name: string }, b: { name: string }) => a.name.localeCompare(b.name, "es");

// Rubros with their accounts, by nature and then by name. Rubros come from `groups` when
// given (so empty ones are listed too); otherwise from the accounts themselves.
export function groupAccountsByRubro(accounts: Account[], groups?: AccountGroup[]): RubroWithAccounts[] {
  const rubros = new Map<string, RubroWithAccounts>();
  for (const g of groups ?? []) {
    rubros.set(g.id, { id: g.id, name: g.name, nature: g.nature, balance: g.balance, isCash: g.isCash, accounts: [] });
  }
  for (const account of accounts) {
    let rubro = rubros.get(account.groupId);
    if (!rubro) {
      if (groups) continue;
      rubro = { id: account.groupId, name: account.groupName, nature: account.nature, balance: 0, accounts: [] };
      rubros.set(account.groupId, rubro);
    }
    rubro.accounts.push(account);
    if (!groups) rubro.balance += account.balance;
  }
  for (const rubro of rubros.values()) rubro.accounts.sort(byName);
  return [...rubros.values()].sort((a, b) => getNatureOrder(a.nature) - getNatureOrder(b.nature) || byName(a, b));
}

// "Alimentos › Carnicería", or just the name when the account is alone in a rubro of its
// own name.
export function accountLabel(account: Pick<Account, "name" | "groupName">): string {
  return account.groupName === account.name ? account.name : `${account.groupName} › ${account.name}`;
}
