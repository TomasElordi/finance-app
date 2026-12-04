"use server";

import { serverFetch } from "@/src/shared/lib/api";
import { session } from "@/src/shared/lib/session";
import { ApiResponse } from "@/src/shared/types/api";
import {
  ChangePasswordActionState,
  ChangePasswordSchema,
} from "../types/change-password-schema";
import { endLocalSession } from "./end-local-session";

// Changes the password. The API closes every session (web and MCP) when it succeeds, so
// this one ends too and the user signs in again with the new password.
export async function changePasswordAction(
  _prev: ChangePasswordActionState,
  formData: FormData,
): Promise<ChangePasswordActionState> {
  const parsed = ChangePasswordSchema.safeParse({
    currentPassword: formData.get("currentPassword") ?? "",
    newPassword: formData.get("newPassword") ?? "",
    confirmPassword: formData.get("confirmPassword") ?? "",
  });
  if (!parsed.success) {
    const { fieldErrors } = parsed.error.flatten();
    return {
      status: "error",
      message: "Revisá los datos.",
      errors: {
        currentPassword: fieldErrors.currentPassword?.[0],
        newPassword: fieldErrors.newPassword?.[0],
        confirmPassword: fieldErrors.confirmPassword?.[0],
      },
    };
  }

  const token = await session.getAccessToken();
  try {
    const response = await serverFetch<ApiResponse<unknown>>("/auth/password", {
      method: "POST",
      // The lockout for wrong passwords is also counted per address.
      forwardClientIp: true,
      body: JSON.stringify({
        currentPassword: parsed.data.currentPassword,
        newPassword: parsed.data.newPassword,
      }),
    });
    if (!response?.success) {
      return {
        status: "error",
        // The API's messages (wrong current password, too many attempts) are for the user.
        message: response?.message || "No se pudo cambiar la contraseña.",
        errors: {},
      };
    }
  } catch {
    return { status: "error", message: "Error de conexión", errors: {} };
  }
  return endLocalSession(token, "password-changed");
}
