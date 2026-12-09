"use server";

import { z } from "zod";
import { revalidateTag, refresh } from "next/cache";
import { apiPath } from "@/src/shared/lib/api-path";
import { serverFetch } from "@/src/shared/lib/api";
import { ApiResponse } from "@/src/shared/types/api";
import { ActionState } from "@/src/shared/types/action-state";
import { CreditCardSchema } from "../types/credit-card";

const Id = z.uuid();

async function send(path: string, method: "POST" | "PUT" | "DELETE", body?: unknown): Promise<ActionState> {
  try {
    const response = await serverFetch<ApiResponse<unknown>>(path, {
      method,
      auth: true,
      ...(body === undefined ? {} : { body: JSON.stringify(body) }),
    });
    if (response && !response.success) {
      return { status: "error", message: response.message, errors: {} };
    }
    // The first card takes the items without a card, so the statement changes too.
    for (const tag of ["credit-cards", "card-items", "cashflow"]) revalidateTag(tag, {});
    refresh();
    return { status: "success" };
  } catch {
    return { status: "error", message: "Error de conexión", errors: {} };
  }
}

// Creates the card, or updates it when the form carries its id.
export async function saveCreditCardAction(_prev: ActionState, formData: FormData): Promise<ActionState> {
  const parsed = CreditCardSchema.safeParse({
    id: formData.get("id"),
    name: formData.get("name"),
    closingDay: formData.get("closingDay"),
    dueDay: formData.get("dueDay"),
    paymentAccountId: formData.get("paymentAccountId"),
    liabilityAccountId: formData.get("liabilityAccountId"),
  });
  if (!parsed.success) return { status: "error", message: parsed.error.issues[0].message, errors: {} };

  const { id, ...body } = parsed.data;
  return id ? send(apiPath`/card/cards/${id}`, "PUT", body) : send("/card/cards", "POST", body);
}

export async function deleteCreditCardAction(id: string): Promise<ActionState> {
  const parsed = Id.safeParse(id);
  if (!parsed.success) return { status: "error", message: "Tarjeta inválida", errors: {} };
  return send(apiPath`/card/cards/${parsed.data}`, "DELETE");
}
