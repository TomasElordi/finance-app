"use server";

import { apiPath } from "@/src/shared/lib/api-path";
import { ActionState } from "@/src/shared/types/action-state";
import { invalid, sendCashflowChange } from "@/src/features/cashflow/actions/cashflow-request";
import { RegisterCardPaymentSchema } from "../types/card-payment";

// Views derived from entries, besides the cash flow.
const ENTRY_TAGS = ["entries", "accounts", "reports", "budget-summary"];

// Books the payment of a card's statement for a month as a journal entry.
export async function registerCardPaymentAction(_prev: ActionState, formData: FormData): Promise<ActionState> {
  const parsed = RegisterCardPaymentSchema.safeParse({
    cardId: formData.get("cardId"),
    year: formData.get("year"),
    month: formData.get("month"),
    date: formData.get("date"),
    paymentAccountId: formData.get("paymentAccountId"),
    unassignedAccountId: formData.get("unassignedAccountId"),
  });
  if (!parsed.success) return invalid(parsed.error.issues[0].message);
  const { cardId, year, month, ...body } = parsed.data;
  return sendCashflowChange(apiPath`/card/cards/${cardId}/statements/${year}/${month}/payment`, "POST", body, ENTRY_TAGS);
}
