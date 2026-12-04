import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("./envs", () => ({ apiBaseUrl: "https://api.test" }));

import { refreshTokens, sessionCookies, tokenSecondsLeft } from "./session-tokens";

function jwt(payload: object) {
  const part = (value: object) => Buffer.from(JSON.stringify(value)).toString("base64url");
  return `${part({ alg: "HS256", typ: "JWT" })}.${part(payload)}.signature`;
}

const auth = {
  accessToken: "new-access",
  refreshToken: "new-refresh",
  user: { id: "u1", name: "Ana", email: "ana@example.com" },
};

describe("tokenSecondsLeft", () => {
  const now = Date.parse("2026-12-01T12:00:00Z");
  const nowSeconds = now / 1000;

  it("returns the seconds until exp", () => {
    expect(tokenSecondsLeft(jwt({ exp: nowSeconds + 90 }), now)).toBe(90);
  });

  it.each([
    ["missing", null],
    ["empty", ""],
    ["expired", jwt({ exp: nowSeconds - 1 })],
    ["expiring now", jwt({ exp: nowSeconds })],
    ["without exp", jwt({ sub: "u1" })],
    ["malformed", "not-a-jwt"],
  ])("returns 0 for a %s token", (_label, token) => {
    expect(tokenSecondsLeft(token, now)).toBe(0);
  });
});

describe("sessionCookies", () => {
  it("lists access token, refresh token and user name", () => {
    expect(sessionCookies(auth)).toEqual([
      ["accessToken", "new-access"],
      ["refreshToken", "new-refresh"],
      ["userName", "Ana"],
    ]);
  });
});

describe("refreshTokens", () => {
  const fetchMock = vi.fn();

  beforeEach(() => {
    fetchMock.mockReset();
    vi.stubGlobal("fetch", fetchMock);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("posts the refresh token to the API and returns the new pair", async () => {
    fetchMock.mockResolvedValue(Response.json({ success: true, message: "", data: auth }));

    await expect(refreshTokens("old-refresh")).resolves.toEqual(auth);

    expect(fetchMock).toHaveBeenCalledWith("https://api.test/auth/refresh", expect.objectContaining({
      method: "POST",
      body: JSON.stringify({ refreshToken: "old-refresh" }),
    }));
  });

  it("returns null when the API refuses the token", async () => {
    fetchMock.mockResolvedValue(Response.json({ success: false, message: "Invalid", data: null }, { status: 400 }));
    await expect(refreshTokens("used")).resolves.toBeNull();
  });

  it("returns null for a 200 without tokens", async () => {
    fetchMock.mockResolvedValue(Response.json({ success: true, message: "", data: { user: auth.user } }));
    await expect(refreshTokens("x")).resolves.toBeNull();
  });

  it("returns null when the API can't be reached", async () => {
    fetchMock.mockRejectedValue(new Error("down"));
    await expect(refreshTokens("x")).resolves.toBeNull();
  });
});
