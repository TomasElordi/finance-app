import { cacheTag } from "next/dist/server/use-cache/cache-tag";
import { fetchApiData } from "@/src/shared/lib/api";
import { MonthlyAmount } from "../types/expenses";
import { ExpensesFilter } from "../utils/expenses-filter";
import { session } from "@/src/shared/lib/session";

async function fetchExpenseTrend(
  token: string,
  year: number,
  month: number,
  filterParam: string,
): Promise<MonthlyAmount[]> {
  "use cache";
  cacheTag("reports");
  return fetchApiData<MonthlyAmount[]>(
    `/report/expense-trend?year=${year}&month=${month}&months=12${filterParam}`,
    token,
  );
}

// The 12 months ending at year/month: every expense, or only the selected rubro or account.
export async function getExpenseTrend(
  year: number,
  month: number,
  filter?: ExpensesFilter,
): Promise<MonthlyAmount[]> {
  const token = await session.getAccessToken();
  if (!token) return [];
  const filterParam = filter?.id
    ? `&${filter.view === "cuenta" ? "accountId" : "groupId"}=${encodeURIComponent(filter.id)}`
    : "";
  return fetchExpenseTrend(token, year, month, filterParam);
}
