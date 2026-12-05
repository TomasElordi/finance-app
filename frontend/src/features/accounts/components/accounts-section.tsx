import { getAccounts } from "@/src/features/accounts/data/get-accounts";
import { getAccountGroups } from "@/src/features/accounts/data/get-account-groups";
import AccountsView from "./accounts-view";

export default async function AccountsSection() {
  const [accounts, groups] = await Promise.all([getAccounts(), getAccountGroups()]);
  return <AccountsView accounts={accounts} groups={groups} />;
}
