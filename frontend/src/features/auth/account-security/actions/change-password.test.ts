import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({
  serverFetch: vi.fn(),
  sessionCacheTag: (token: string) => `session:hash-of-${token}`,
}));
vi.mock("@/src/shared/lib/session", () => ({
  session: { getAccessToken: vi.fn(), clear: vi.fn() },
}));
vi.mock("next/cache", () => ({ updateTag: vi.fn() }));
vi.mock("next/navigation", () => ({
  redirect: vi.fn(() => {
    throw new Error("NEXT_REDIRECT");
  }),
}));

import { updateTag } from "next/cache";
import { redirect } from "next/navigation";
import { serverFetch } from "@/src/shared/lib/api";
import { session } from "@/src/shared/lib/session";
import { changePasswordAction } from "./change-password";

const fetchMock = vi.mocked(serverFetch);
const idle = { status: "idle" } as const;
const valid = { currentPassword: "old-password", newPassword: "new-password", confirmPassword: "new-password" };

function form(values: Record<string, string>) {
  const data = new FormData();
  for (const [k, v] of Object.entries(values)) data.append(k, v);
  return data;
}

beforeEach(() => {
  fetchMock.mockReset();
  vi.mocked(session.clear).mockClear();
  vi.mocked(updateTag).mockClear();
  vi.mocked(redirect).mockClear();
  vi.mocked(session.getAccessToken).mockResolvedValue("tok");
});

describe("changePasswordAction", () => {
  it("changes the password, ends this session and goes to login with a notice", async () => {
    fetchMock.mockResolvedValue({ success: true, message: "", data: {} });

    await expect(changePasswordAction(idle, form(valid))).rejects.toThrow("NEXT_REDIRECT");

    expect(fetchMock).toHaveBeenCalledWith("/auth/password", {
      method: "POST",
      forwardClientIp: true,
      body: JSON.stringify({ currentPassword: "old-password", newPassword: "new-password" }),
    });
    expect(updateTag).toHaveBeenCalledWith("session:hash-of-tok");
    expect(session.clear).toHaveBeenCalled();
    expect(redirect).toHaveBeenCalledWith("/login?notice=password-changed");
  });

  it("returns field errors without calling the API", async () => {
    const result = await changePasswordAction(idle, form({ ...valid, confirmPassword: "other" }));

    expect(result).toMatchObject({ status: "error", errors: { confirmPassword: "Las contraseñas no coinciden." } });
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("treats missing fields as empty", async () => {
    const result = await changePasswordAction(idle, new FormData());
    expect(result.status).toBe("error");
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("shows the API's message (wrong current password) and keeps the session", async () => {
    fetchMock.mockResolvedValue({ success: false, message: "La contraseña actual es incorrecta.", data: null });

    const result = await changePasswordAction(idle, form(valid));

    expect(result).toEqual({ status: "error", message: "La contraseña actual es incorrecta.", errors: {} });
    expect(session.clear).not.toHaveBeenCalled();
    expect(redirect).not.toHaveBeenCalled();
  });

  it("uses a generic message for an empty or unexpected answer (e.g. a 401)", async () => {
    fetchMock.mockResolvedValue(null);
    expect(await changePasswordAction(idle, form(valid))).toMatchObject({
      status: "error",
      message: "No se pudo cambiar la contraseña.",
    });
    expect(session.clear).not.toHaveBeenCalled();
  });

  it("returns a connection error when the request throws", async () => {
    fetchMock.mockRejectedValue(new Error("down"));
    expect(await changePasswordAction(idle, form(valid))).toEqual({
      status: "error",
      message: "Error de conexión",
      errors: {},
    });
  });
});
