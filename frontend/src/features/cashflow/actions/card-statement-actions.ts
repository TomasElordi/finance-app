"use server";

import { z } from "zod";
import { apiPath } from "@/src/shared/lib/api-path";
import { ActionState } from "@/src/shared/types/action-state";
import { invalid, sendCashflowChange } from "./cashflow-request";

const Input = z.object({
  cardId: z.uuid(),
  year: z.number().int().min(2000).max(2100),
  month: z.number().int().min(1).max(12),
  paid: z.boolean(),
});

// Marks a card's statement for a month as paid (or not), so the cash flow stops projecting it.
export async function setCardStatementPaidAction(cardId: string, year: number, month: number, paid: boolean): Promise<ActionState> {
  const parsed = Input.safeParse({ cardId, year, month, paid });
  if (!parsed.success) return invalid("Resumen inválido");
  const d = parsed.data;
  return sendCashflowChange(apiPath`/card/cards/${d.cardId}/statements/${d.year}/${d.month}/paid`, "PUT", { paid: d.paid });
}
