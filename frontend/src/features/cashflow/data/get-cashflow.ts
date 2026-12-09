import { cacheTag } from "next/dist/server/use-cache/cache-tag";
import { fetchApiData } from "@/src/shared/lib/api";
import { session } from "@/src/shared/lib/session";
import { Cashflow, CashflowEvent } from "../types/cashflow";

async function fetchCashflow(token: string, year: number, month: number): Promise<Cashflow> {
  "use cache";
  cacheTag("cashflow");
  return fetchApiData<Cashflow>(`/cashflow?year=${year}&month=${month}`, token);
}

export async function getCashflow(year: number, month: number): Promise<Cashflow | null> {
  const token = await session.getAccessToken();
  if (!token) return null;
  return fetchCashflow(token, year, month);
}

async function fetchCashflowEvents(token: string, year: number, month: number): Promise<CashflowEvent[]> {
  "use cache";
  cacheTag("cashflow");
  return fetchApiData<CashflowEvent[]>(`/cashflow/events?year=${year}&month=${month}`, token);
}

export async function getCashflowEvents(year: number, month: number): Promise<CashflowEvent[]> {
  const token = await session.getAccessToken();
  if (!token) return [];
  return fetchCashflowEvents(token, year, month);
}
