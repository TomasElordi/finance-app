import { cacheTag } from "next/dist/server/use-cache/cache-tag";
import { fetchApiData } from "@/src/shared/lib/api";
import { AccountMovement } from "../types/expenses";
import { ExpensesFilter } from "../utils/expenses-filter";
import { session } from "@/src/shared/lib/session";

async function fetchAccountMovements(
  token: string,
  filterParam: string,
  year: number,
  month: number,
): Promise<AccountMovement[]> {
  "use cache";
  cacheTag("reports");
  return fetchApiData<AccountMovement[]>(
    `/report/account-movements?${filterParam}&year=${year}&month=${month}`,
    token,
  );
}

// Movements of the selected rubro's accounts, or of the selected account, in a month.
export async function getAccountMovements(
  filter: ExpensesFilter & { id: string },
  year: number,
  month: number,
): Promise<AccountMovement[]> {
  const token = await session.getAccessToken();
  if (!token) return [];
  const filterParam = `${filter.view === "cuenta" ? "accountId" : "groupId"}=${encodeURIComponent(filter.id)}`;
  return fetchAccountMovements(token, filterParam, year, month);
}
