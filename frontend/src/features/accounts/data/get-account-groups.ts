import { cacheTag } from "next/dist/server/use-cache/cache-tag";
import { fetchApiData } from "@/src/shared/lib/api";
import { AccountGroup } from "../types/account";
import { session } from "@/src/shared/lib/session";

async function fetchAccountGroups(token: string): Promise<AccountGroup[]> {
  "use cache";
  // Same tag as the accounts: any change to one can change the other.
  cacheTag("accounts");
  const data = await fetchApiData<{ groups: AccountGroup[] }>("/account-group", token);
  return data.groups;
}

export async function getAccountGroups(): Promise<AccountGroup[]> {
  const token = await session.getAccessToken();
  if (!token) return [];
  return fetchAccountGroups(token);
}
