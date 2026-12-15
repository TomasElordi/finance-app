"use server";

import { revalidateTag, refresh } from "next/cache";
import { apiPath } from "@/src/shared/lib/api-path";
import { serverFetch } from "@/src/shared/lib/api";
import { ApiResponse } from "@/src/shared/types/api";
import { ActionState } from "@/src/shared/types/action-state";
import {
  ContributionPlan,
  IncomeInput,
  InvestmentActivity,
  InvestmentGroupInput,
  QuotesResult,
  TradeInput,
  InvestmentHoldingInput,
  InvestmentPricesInput,
  BrokerPpcInput,
} from "../types/investment";

export type InvestmentActionState = ActionState<Record<string, never>>;

// `path` may be a function so that apiPath (which throws on an unsafe id) runs inside the
// try: a bad id must come back as { status: "error" }, like any other failure.
async function send(path: string | (() => string), method: string, body?: unknown): Promise<InvestmentActionState> {
  try {
    const url = typeof path === "function" ? path() : path;
    const response = await serverFetch<ApiResponse<unknown> | null>(url, {
      method,
      auth: true,
      body: body === undefined ? undefined : JSON.stringify(body),
    });
    // 204 No Content comes back as null.
    if (response && !response.success) {
      return { status: "error", message: response.message ?? "Error al guardar", errors: {} };
    }
    revalidateTag("investments", {});
    refresh();
    return { status: "success" };
  } catch {
    return { status: "error", message: "Error de conexión", errors: {} };
  }
}

export async function updatePortfolioAction(input: { targetAmountUsd: number; usdRate: number }) {
  return send("/investments/portfolio", "PUT", input);
}

export async function updatePricesAction(input: InvestmentPricesInput) {
  return send("/investments/prices", "PUT", input);
}

export async function setBrokerPpcAction(input: BrokerPpcInput) {
  return send("/investments/broker-ppc", "PUT", input);
}

export async function saveGroupAction(input: InvestmentGroupInput, id?: string) {
  return id
    ? send(() => apiPath`/investments/groups/${id}`, "PUT", input)
    : send("/investments/groups", "POST", input);
}

export async function deleteGroupAction(id: string) {
  return send(() => apiPath`/investments/groups/${id}`, "DELETE");
}

export async function saveHoldingAction(input: InvestmentHoldingInput, id?: string) {
  return id
    ? send(() => apiPath`/investments/holdings/${id}`, "PUT", input)
    : send("/investments/holdings", "POST", input);
}

export async function deleteHoldingAction(id: string) {
  return send(() => apiPath`/investments/holdings/${id}`, "DELETE");
}

// Only a holding with quantity 0 can be archived; the API says so otherwise.
// One-time: moves the history (PPC, income, chart) from CCL to the MEP of each date.
export async function rebaseToMepAction() {
  return send("/investments/rebase-mep", "POST");
}

export async function setHoldingArchivedAction(id: string, archived: boolean) {
  return archived
    ? send(() => apiPath`/investments/holdings/${id}/archive`, "POST")
    : send(() => apiPath`/investments/holdings/${id}/unarchive`, "POST");
}

// A what-if computed by the API (same logic the MCP tool uses); nothing is saved.
export async function simulateContributionAction(
  amount: number,
  currency: "USD" | "ARS",
): Promise<{ status: "success"; plan: ContributionPlan } | { status: "error"; message: string }> {
  try {
    const response = await serverFetch<ApiResponse<ContributionPlan>>("/investments/simulate", {
      method: "POST",
      auth: true,
      body: JSON.stringify({ amount, currency }),
    });
    if (!response?.success || !response.data) {
      return { status: "error", message: response?.message ?? "No se pudo simular" };
    }
    return { status: "success", plan: response.data };
  } catch {
    return { status: "error", message: "Error de conexión" };
  }
}

export async function addTradeAction(holdingId: string, input: TradeInput) {
  return send("/investments/trades", "POST", { ...input, holdingId });
}

export async function deleteTradeAction(id: string) {
  return send(() => apiPath`/investments/trades/${id}`, "DELETE");
}

export async function addIncomeAction(input: IncomeInput) {
  return send("/investments/incomes", "POST", input);
}

export async function deleteIncomeAction(id: string) {
  return send(() => apiPath`/investments/incomes/${id}`, "DELETE");
}

// Read on demand when a holding's activity sheet opens (not part of the page data).
export async function getActivityAction(holdingId: string): Promise<InvestmentActivity | null> {
  try {
    const response = await serverFetch<ApiResponse<InvestmentActivity>>(
      apiPath`/investments/activity?holdingId=${holdingId}`,
      { auth: true },
    );
    return response?.success ? response.data : null;
  } catch {
    return null;
  }
}

// The IOL credentials go straight to our API for this one request; nothing keeps them.
export async function fetchIolQuotesAction(
  username: string,
  password: string,
): Promise<{ status: "success"; result: QuotesResult } | { status: "error"; message: string }> {
  try {
    const response = await serverFetch<ApiResponse<QuotesResult>>("/investments/quotes/iol", {
      method: "POST",
      auth: true,
      body: JSON.stringify({ username, password }),
    });
    if (!response?.success || !response.data) {
      return { status: "error", message: response?.message ?? "No se pudieron traer las cotizaciones" };
    }
    revalidateTag("investments", {});
    refresh();
    return { status: "success", result: response.data };
  } catch {
    return { status: "error", message: "Error de conexión" };
  }
}
