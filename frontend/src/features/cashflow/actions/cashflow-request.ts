import { serverFetch } from "@/src/shared/lib/api";
import { ApiResponse } from "@/src/shared/types/api";
import { ActionState } from "@/src/shared/types/action-state";
import { revalidateTag, refresh } from "next/cache";

// Sends a change that the cash flow shows and refreshes it. Extra tags for changes that other
// views show too (a confirmed event is a journal entry).
export async function sendCashflowChange(
  path: string,
  method: "POST" | "PUT" | "DELETE",
  body?: unknown,
  tags: string[] = [],
): Promise<ActionState> {
  try {
    const response = await serverFetch<ApiResponse<unknown>>(path, {
      method,
      auth: true,
      ...(body === undefined ? {} : { body: JSON.stringify(body) }),
    });

    if (response && !response.success) {
      return { status: "error", message: response.message, errors: {} };
    }

    for (const tag of ["cashflow", ...tags]) revalidateTag(tag, {});
    refresh();
    return { status: "success" };
  } catch {
    return { status: "error", message: "Error de conexión", errors: {} };
  }
}

export function invalid(message: string): ActionState {
  return { status: "error", message, errors: {} };
}
