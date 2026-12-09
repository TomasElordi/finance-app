import { getAccountGroups } from "@/src/features/accounts/data/get-account-groups";
import { getAccounts } from "@/src/features/accounts/data/get-accounts";
import { getBudgets } from "@/src/features/budget/data/get-budgets";
import { getCashflow, getCashflowEvents } from "../data/get-cashflow";
import CashflowView from "./cashflow-view";

export default async function CashflowSection({ year, month }: { year: number; month: number }) {
  const [flow, events, accounts, groups, budgets] = await Promise.all([
    getCashflow(year, month),
    getCashflowEvents(year, month),
    getAccounts(),
    getAccountGroups(),
    getBudgets(year, month),
  ]);
  if (!flow) return null;

  const cashGroupIds = new Set(groups.filter((g) => g.isCash).map((g) => g.id));
  const active = accounts.filter((a) => !a.archived);
  const byId = new Map(accounts.map((a) => [a.id, a]));
  const budgeted = budgets
    .map((b) => ({ account: byId.get(b.accountId), amount: b.amount }))
    .filter((b): b is { account: NonNullable<typeof b.account>; amount: number } => b.account !== undefined)
    .sort((a, b) => a.account.name.localeCompare(b.account.name, "es"));

  return (
    <CashflowView
      flow={flow}
      events={events}
      cashAccounts={active.filter((a) => cashGroupIds.has(a.groupId))}
      counterpartAccounts={active.filter((a) => !cashGroupIds.has(a.groupId))}
      budgeted={budgeted}
      year={year}
      month={month}
    />
  );
}
