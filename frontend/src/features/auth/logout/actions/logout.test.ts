import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({
  serverFetch: vi.fn(),
  sessionCacheTag: (token: string) => `session:hash-of-${token.length}`,
}));
vi.mock("@/src/shared/lib/session", () => ({
  session: { getAccessToken: vi.fn(), getRefreshToken: vi.fn(), clear: vi.fn() },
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
import { logoutAction } from "./logout";

const fetchMock = vi.mocked(serverFetch);

beforeEach(() => {
  vi.spyOn(console, "log").mockImplementation(() => {});
});

describe("logoutAction", () => {
  it("revokes the token in the API, expires its cache, clears cookies and goes to login", async () => {
    vi.mocked(session.getAccessToken).mockResolvedValue("tok-1");
    vi.mocked(session.getRefreshToken).mockResolvedValue("refresh-1");
    fetchMock.mockResolvedValue(null);

    await expect(logoutAction()).rejects.toThrow("NEXT_REDIRECT");

    expect(fetchMock).toHaveBeenCalledWith("/auth/logout", {
      method: "POST",
      body: JSON.stringify({ refreshToken: "refresh-1" }),
    });
    expect(updateTag).toHaveBeenCalledWith("session:hash-of-5");
    expect(session.clear).toHaveBeenCalled();
    expect(redirect).toHaveBeenCalledWith("/login");
  });

  it("still logs out locally when the API revoke fails", async () => {
    vi.mocked(session.getAccessToken).mockResolvedValue("tok-1");
    fetchMock.mockRejectedValue(new Error("down"));

    await expect(logoutAction()).rejects.toThrow("NEXT_REDIRECT");

    expect(updateTag).toHaveBeenCalled();
    expect(session.clear).toHaveBeenCalled();
    expect(redirect).toHaveBeenCalledWith("/login");
  });

  it("skips the API when there is no token", async () => {
    vi.mocked(session.getAccessToken).mockResolvedValue(null);

    await expect(logoutAction()).rejects.toThrow("NEXT_REDIRECT");

    expect(fetchMock).not.toHaveBeenCalled();
    expect(updateTag).not.toHaveBeenCalled();
    expect(session.clear).toHaveBeenCalled();
  });
});
