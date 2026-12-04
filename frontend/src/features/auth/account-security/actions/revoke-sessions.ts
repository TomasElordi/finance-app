"use server";

import { serverFetch } from "@/src/shared/lib/api";
import { session } from "@/src/shared/lib/session";
import { ApiResponse } from "@/src/shared/types/api";
import { endLocalSession } from "./end-local-session";

export type RevokeSessionsResult = { status: "error"; message: string };

// Closes every web session of the account, this one included. MCP clients stay connected.
export async function revokeSessionsAction(): Promise<RevokeSessionsResult> {
  const token = await session.getAccessToken();
  try {
    const response = await serverFetch<ApiResponse<unknown>>("/auth/sessions/revoke", {
      method: "POST",
    });
    if (!response?.success) {
      return { status: "error", message: "No se pudieron cerrar las sesiones." };
    }
  } catch {
    return { status: "error", message: "Error de conexión" };
  }
  return endLocalSession(token, "sessions-closed");
}
