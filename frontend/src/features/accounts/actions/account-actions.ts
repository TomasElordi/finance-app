"use server";

import { z } from "zod";
import { apiPath } from "@/src/shared/lib/api-path";
import { ActionState } from "@/src/shared/types/action-state";
import { invalid, sendAccountChange } from "./rubro-request";

const Id = z.uuid();

// The API checks the zero balance and the running card purchases, and returns why it can't.
export async function archiveAccount(id: string): Promise<ActionState> {
  const parsed = Id.safeParse(id);
  if (!parsed.success) return invalid("Cuenta inválida");
  return sendAccountChange(apiPath`/account/${parsed.data}/archive`, "POST");
}

export async function unarchiveAccount(id: string): Promise<ActionState> {
  const parsed = Id.safeParse(id);
  if (!parsed.success) return invalid("Cuenta inválida");
  return sendAccountChange(apiPath`/account/${parsed.data}/unarchive`, "POST");
}
