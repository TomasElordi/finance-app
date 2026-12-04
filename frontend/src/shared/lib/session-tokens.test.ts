import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

const envs = vi.hoisted(() => ({
  apiBaseUrl: "https://api.test",
  clientIpForwardSecret: undefined as string | undefined,
}));
vi.mock("./envs", () => envs);

import { forwardedIpHeaders, refreshTokens, sessionCookies, tokenSecondsLeft } from "./session-tokens";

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

describe("forwardedIpHeaders", () => {
  afterEach(() => {
    envs.clientIpForwardSecret = undefined;
  });

  it("sends nothing without the shared secret", () => {
    expect(forwardedIpHeaders(new Headers({ "x-real-ip": "203.0.113.7" }))).toEqual({});
  });

  it("prefers x-real-ip and sends it with the secret", () => {
    envs.clientIpForwardSecret = "abc123";
    expect(forwardedIpHeaders(new Headers({ "x-real-ip": "203.0.113.7", "x-forwarded-for": "198.51.100.1" }))).toEqual({
      "X-Client-Ip": "203.0.113.7",
      "X-Client-Ip-Secret": "abc123",
    });
  });

  it("falls back to the first x-forwarded-for address", () => {
    envs.clientIpForwardSecret = "abc123";
    expect(forwardedIpHeaders(new Headers({ "x-forwarded-for": "198.51.100.1, 10.0.0.1" }))["X-Client-Ip"]).toBe("198.51.100.1");
  });

  it("sends nothing when the request has no address", () => {
    envs.clientIpForwardSecret = "abc123";
    expect(forwardedIpHeaders(new Headers())).toEqual({});
  });
});
