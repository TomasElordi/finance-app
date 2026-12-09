import { cacheTag } from "next/dist/server/use-cache/cache-tag";
import { fetchApiData } from "@/src/shared/lib/api";
import { session } from "@/src/shared/lib/session";
import { CreditCard } from "../types/credit-card";

async function fetchCreditCards(token: string): Promise<CreditCard[]> {
  "use cache";
  cacheTag("credit-cards");
  return fetchApiData<CreditCard[]>("/card/cards", token);
}

export async function getCreditCards(): Promise<CreditCard[]> {
  const token = await session.getAccessToken();
  if (!token) return [];
  return fetchCreditCards(token);
}
