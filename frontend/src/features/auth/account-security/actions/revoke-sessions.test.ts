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
import { revokeSessionsAction } from "./revoke-sessions";

const fetchMock = vi.mocked(serverFetch);

beforeEach(() => {
  fetchMock.mockReset();
  vi.mocked(session.clear).mockClear();
  vi.mocked(redirect).mockClear();
  vi.mocked(session.getAccessToken).mockResolvedValue("tok");
});

describe("revokeSessionsAction", () => {
  it("closes every session in the API, then this one, and goes to login with a notice", async () => {
    fetchMock.mockResolvedValue({ success: true, message: "", data: {} });

    await expect(revokeSessionsAction()).rejects.toThrow("NEXT_REDIRECT");

    expect(fetchMock).toHaveBeenCalledWith("/auth/sessions/revoke", { method: "POST" });
    expect(updateTag).toHaveBeenCalledWith("session:hash-of-tok");
    expect(session.clear).toHaveBeenCalled();
    expect(redirect).toHaveBeenCalledWith("/login?notice=sessions-closed");
  });

  it("returns an error and keeps the session when the API fails or answers with nothing", async () => {
    fetchMock.mockResolvedValueOnce({ success: false, message: "x", data: null });
    expect(await revokeSessionsAction()).toEqual({ status: "error", message: "No se pudieron cerrar las sesiones." });
    fetchMock.mockResolvedValueOnce(null);
    expect((await revokeSessionsAction()).status).toBe("error");
    expect(session.clear).not.toHaveBeenCalled();
  });

  it("returns a connection error when the request throws", async () => {
    fetchMock.mockRejectedValue(new Error("down"));
    expect(await revokeSessionsAction()).toEqual({ status: "error", message: "Error de conexión" });
  });
});
