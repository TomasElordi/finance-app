"use server";

import { z } from "zod";
import { apiPath } from "@/src/shared/lib/api-path";
import { ActionState } from "@/src/shared/types/action-state";
import { NatureType } from "@/src/features/accounts/types/account";
import { CreateRubroSchema, RubroNameSchema } from "@/src/features/accounts/types/create-account-schema";
import { invalid, sendAccountChange } from "./rubro-request";

const Id = z.uuid();

export async function createRubroAction(_prev: ActionState, formData: FormData): Promise<ActionState> {
  const parsed = CreateRubroSchema.safeParse({ name: formData.get("name"), nature: formData.get("nature") });
  if (!parsed.success) return invalid(parsed.error.issues[0].message);
  return sendAccountChange("/account-group", "POST", { name: parsed.data.name, nature: NatureType[parsed.data.nature] });
}

export async function renameRubroAction(_prev: ActionState, formData: FormData): Promise<ActionState> {
  const id = Id.safeParse(formData.get("id"));
  const name = RubroNameSchema.safeParse(formData.get("name"));
  if (!id.success) return invalid("Rubro inválido");
  if (!name.success) return invalid(name.error.issues[0].message);
  return sendAccountChange(apiPath`/account-group/${id.data}`, "PUT", { name: name.data });
}

export async function mergeRubroAction(_prev: ActionState, formData: FormData): Promise<ActionState> {
  const id = Id.safeParse(formData.get("id"));
  const target = Id.safeParse(formData.get("targetGroupId"));
  if (!id.success) return invalid("Rubro inválido");
  if (!target.success) return invalid("Elegí el rubro de destino");
  return sendAccountChange(apiPath`/account-group/${id.data}/merge`, "POST", { targetGroupId: target.data });
}

export async function deleteRubroAction(_prev: ActionState, formData: FormData): Promise<ActionState> {
  const id = Id.safeParse(formData.get("id"));
  if (!id.success) return invalid("Rubro inválido");
  return sendAccountChange(apiPath`/account-group/${id.data}`, "DELETE");
}

export async function setRubroArchivedAction(id: string, archived: boolean): Promise<ActionState> {
  const parsed = Id.safeParse(id);
  if (!parsed.success) return invalid("Rubro inválido");
  return sendAccountChange(
    archived ? apiPath`/account-group/${parsed.data}/archive` : apiPath`/account-group/${parsed.data}/unarchive`,
    "POST",
  );
}

export async function updateAccountAction(_prev: ActionState, formData: FormData): Promise<ActionState> {
  const id = Id.safeParse(formData.get("id"));
  const name = RubroNameSchema.safeParse(formData.get("name"));
  const groupId = Id.safeParse(formData.get("groupId"));
  if (!id.success) return invalid("Cuenta inválida");
  if (!name.success) return invalid(name.error.issues[0].message);
  if (!groupId.success) return invalid("Elegí un rubro");
  return sendAccountChange(apiPath`/account/${id.data}`, "PUT", { name: name.data, groupId: groupId.data });
}

// Marks an Asset rubro as cash (Disponibilidades): the cash flow follows its accounts.
export async function setRubroCashAction(id: string, isCash: boolean): Promise<ActionState> {
  const parsed = Id.safeParse(id);
  if (!parsed.success) return invalid("Rubro inválido");
  return sendAccountChange(apiPath`/account-group/${parsed.data}/cash`, "PUT", { isCash: isCash === true });
}
