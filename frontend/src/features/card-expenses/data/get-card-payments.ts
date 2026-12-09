import { cacheTag } from "next/dist/server/use-cache/cache-tag";
import { apiPath } from "@/src/shared/lib/api-path";
import { fetchApiData } from "@/src/shared/lib/api";
import { session } from "@/src/shared/lib/session";
import { CardStatementPayment } from "../types/card-payment";

async function fetchCardPayments(token: string, year: number, month: number): Promise<CardStatementPayment[]> {
  "use cache";
  // Paying books an entry and marks the statement paid, which the cash flow shows too.
  cacheTag("card-items", "credit-cards", "cashflow", "entries");
  return fetchApiData<CardStatementPayment[]>(apiPath`/card/statements/${year}/${month}/payments`, token);
}

export async function getCardPayments(year: number, month: number): Promise<CardStatementPayment[]> {
  const token = await session.getAccessToken();
  if (!token) return [];
  return fetchCardPayments(token, year, month);
}
