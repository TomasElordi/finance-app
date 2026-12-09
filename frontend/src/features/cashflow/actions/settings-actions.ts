"use server";

import { z } from "zod";
import { apiPath } from "@/src/shared/lib/api-path";
import { ActionState } from "@/src/shared/types/action-state";
import { CashCushionSchema, ExpectedDaySchema } from "../types/cashflow-schemas";
import { invalid, sendCashflowChange } from "./cashflow-request";

const Id = z.uuid();

export async function setCashCushionAction(_prev: ActionState, formData: FormData): Promise<ActionState> {
  const parsed = CashCushionSchema.safeParse(formData.get("cashCushion"));
  if (!parsed.success) return invalid(parsed.error.issues[0].message);
  return sendCashflowChange("/cashflow/settings", "PUT", { cashCushion: parsed.data });
}

// The day of the month an expense account's budget is usually paid; empty spreads it.
export async function setExpectedDayAction(accountId: string, day: string): Promise<ActionState> {
  const id = Id.safeParse(accountId);
  if (!id.success) return invalid("Cuenta inválida");
  const parsed = ExpectedDaySchema.safeParse(day);
  if (!parsed.success) return invalid(parsed.error.issues[0].message);
  return sendCashflowChange(apiPath`/account/${id.data}/expected-day`, "PUT", { expectedDay: parsed.data }, ["accounts"]);
}
