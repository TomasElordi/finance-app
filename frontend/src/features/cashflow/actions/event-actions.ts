"use server";

import { z } from "zod";
import { apiPath } from "@/src/shared/lib/api-path";
import { ActionState } from "@/src/shared/types/action-state";
import { CashflowEventSchema, ConfirmEventSchema } from "../types/cashflow-schemas";
import { invalid, sendCashflowChange } from "./cashflow-request";

const Id = z.uuid();
// A confirmed event becomes a journal entry: everything derived from entries changes.
const ENTRY_TAGS = ["entries", "accounts", "reports", "budget-summary"];

// Creates the event, or updates it when the form carries its id.
export async function saveCashflowEventAction(_prev: ActionState, formData: FormData): Promise<ActionState> {
  const parsed = CashflowEventSchema.safeParse({
    id: formData.get("id"),
    date: formData.get("date"),
    title: formData.get("title"),
    amount: formData.get("amount"),
    type: formData.get("type"),
    accountId: formData.get("accountId"),
    counterpartAccountId: formData.get("counterpartAccountId"),
    repeats: formData.get("repeats"),
  });
  if (!parsed.success) return invalid(parsed.error.issues[0].message);

  const { id, ...body } = parsed.data;
  return id
    ? sendCashflowChange(apiPath`/cashflow/events/${id}`, "PUT", body)
    : sendCashflowChange("/cashflow/events", "POST", body);
}

export async function confirmCashflowEventAction(_prev: ActionState, formData: FormData): Promise<ActionState> {
  const parsed = ConfirmEventSchema.safeParse({
    id: formData.get("id"),
    date: formData.get("date"),
    counterpartAccountId: formData.get("counterpartAccountId"),
  });
  if (!parsed.success) return invalid(parsed.error.issues[0].message);
  const { id, ...body } = parsed.data;
  return sendCashflowChange(apiPath`/cashflow/events/${id}/confirm`, "POST", body, ENTRY_TAGS);
}

export async function deleteCashflowEventAction(id: string): Promise<ActionState> {
  const parsed = Id.safeParse(id);
  if (!parsed.success) return invalid("Evento inválido");
  return sendCashflowChange(apiPath`/cashflow/events/${parsed.data}`, "DELETE");
}

export async function replicateCashflowEventsAction(year: number, month: number): Promise<ActionState> {
  try {
    return await sendCashflowChange(apiPath`/cashflow/events/replicate-previous?year=${year}&month=${month}`, "POST");
  } catch {
    return invalid("Período inválido");
  }
}
