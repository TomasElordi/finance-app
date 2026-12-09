"use server";

import { serverFetch } from "@/src/shared/lib/api";
import { ApiResponse } from "@/src/shared/types/api";
import { revalidateTag, refresh } from "next/cache";
import { CreateAccountSchema, NEW_RUBRO } from "@/src/features/accounts/types/create-account-schema";
import { CreateAccountActionState } from "@/src/features/accounts/types/create-account-action-state";
import { Account, AccountGroup, NatureType } from "@/src/features/accounts/types/account";

export async function createAccountAction(
  _prevState: CreateAccountActionState,
  formData: FormData,
): Promise<CreateAccountActionState> {
  const raw = {
    name: formData.get("name"),
    nature: formData.get("nature"),
    group: formData.get("group"),
    newGroupName: formData.get("newGroupName"),
  };

  const parsed = CreateAccountSchema.safeParse(raw);
  if (!parsed.success) {
    const { fieldErrors } = parsed.error.flatten();
    return {
      status: "error",
      message: "Datos inválidos.",
      errors: {
        name: fieldErrors.name?.[0],
        nature: fieldErrors.nature?.[0],
        group: fieldErrors.group?.[0],
        newGroupName: fieldErrors.newGroupName?.[0],
      },
    };
  }

  // The API takes enum names only ("Equity", not 2).
  const nature = NatureType[parsed.data.nature];

  try {
    let groupId = parsed.data.group;
    if (groupId === NEW_RUBRO) {
      const created = await serverFetch<ApiResponse<AccountGroup>>("/account-group", {
        method: "POST",
        auth: true,
        body: JSON.stringify({ name: parsed.data.newGroupName, nature }),
      });
      if (!created?.success) {
        return { status: "error", message: created?.message ?? "No se pudo crear el rubro", errors: {} };
      }
      groupId = created.data.id;
      revalidateTag("accounts", {});
    }

    const response = await serverFetch<ApiResponse<Account>>("/account", {
      method: "POST",
      auth: true,
      body: JSON.stringify({ name: parsed.data.name, nature, groupId }),
    });

    if (response && !response.success) {
      return { status: "error", message: response.message, errors: {} };
    }

    revalidateTag("accounts", {});
    revalidateTag("cashflow", {});
    refresh();
    return { status: "success" };
  } catch {
    return { status: "error", message: "Error de conexión", errors: {} };
  }
}
