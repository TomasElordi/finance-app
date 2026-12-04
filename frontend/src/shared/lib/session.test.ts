import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

const store = vi.hoisted(() => {
  const values = new Map<string, string>();
  return {
    values,
    get: vi.fn((name: string) => (values.has(name) ? { name, value: values.get(name)! } : undefined)),
    set: vi.fn((...[name, value]: [name: string, value: string, options?: object]) => void values.set(name, value)),
    delete: vi.fn((name: string) => void values.delete(name)),
  };
});

vi.mock("next/headers", () => ({ cookies: vi.fn(async () => store) }));

function base64url(value: object | string) {
  const text = typeof value === "string" ? value : JSON.stringify(value);
  return Buffer.from(text).toString("base64url");
}

function jwt(payload: object) {
  return `${base64url({ alg: "HS256", typ: "JWT" })}.${base64url(payload)}.signature`;
}

async function loadSession() {
  vi.resetModules();
  return (await import("./session")).session;
}

beforeEach(() => {
  store.values.clear();
  store.get.mockClear();
  store.set.mockClear();
  store.delete.mockClear();
});

afterEach(() => {
  vi.useRealTimers();
});

const auth = {
  accessToken: "tok",
  refreshToken: "refresh",
  user: { id: "u1", name: "Ana", email: "ana@example.com" },
};

describe("session cookies", () => {
  it("stores access token, refresh token and name as httpOnly, lax cookies that live 30 days", async () => {
    const session = await loadSession();
    await session.setTokens(auth);
    const options = { httpOnly: true, secure: false, sameSite: "lax", maxAge: 60 * 60 * 24 * 30 };
    expect(store.set).toHaveBeenCalledWith("accessToken", "tok", options);
    expect(store.set).toHaveBeenCalledWith("refreshToken", "refresh", options);
    expect(store.set).toHaveBeenCalledWith("userName", "Ana", options);
    await expect(session.getAccessToken()).resolves.toBe("tok");
    await expect(session.getRefreshToken()).resolves.toBe("refresh");
    await expect(session.getUserName()).resolves.toBe("Ana");
  });

  it("marks cookies as secure in production", async () => {
    vi.stubEnv("NODE_ENV", "production");
    const session = await loadSession();
    await session.setTokens(auth);
    expect(store.set).toHaveBeenCalledTimes(3);
    for (const call of store.set.mock.calls) {
      expect(call[2]).toMatchObject({ secure: true, httpOnly: true, sameSite: "lax" });
    }
    vi.unstubAllEnvs();
  });

  it("returns null for missing cookies", async () => {
    const session = await loadSession();
    await expect(session.getAccessToken()).resolves.toBeNull();
    await expect(session.getRefreshToken()).resolves.toBeNull();
    await expect(session.getUserName()).resolves.toBeNull();
  });

  it("clear() deletes every session cookie", async () => {
    const session = await loadSession();
    await session.setTokens(auth);
    await session.clear();
    expect(store.delete.mock.calls.map(([name]) => name).sort()).toEqual([
      "accessToken",
      "refreshToken",
      "userName",
    ]);
    expect(store.values.size).toBe(0);
  });
});

describe("session.isAuthenticated", () => {
  const NOW = new Date("2026-12-01T12:00:00Z");
  const nowSeconds = NOW.getTime() / 1000;

  beforeEach(() => {
    vi.useFakeTimers();
    vi.setSystemTime(NOW);
  });

  it("is false without an access token", async () => {
    const session = await loadSession();
    await expect(session.isAuthenticated()).resolves.toBe(false);
  });

  it("is true for a token that hasn't expired", async () => {
    store.values.set("accessToken", jwt({ sub: "u1", exp: nowSeconds + 60 }));
    const session = await loadSession();
    await expect(session.isAuthenticated()).resolves.toBe(true);
  });

  it("is false for an expired token", async () => {
    store.values.set("accessToken", jwt({ sub: "u1", exp: nowSeconds - 1 }));
    const session = await loadSession();
    await expect(session.isAuthenticated()).resolves.toBe(false);
  });

  it("is false for a token that expires exactly now", async () => {
    store.values.set("accessToken", jwt({ sub: "u1", exp: nowSeconds }));
    const session = await loadSession();
    await expect(session.isAuthenticated()).resolves.toBe(false);
  });

  it("is false for a token without exp", async () => {
    store.values.set("accessToken", jwt({ sub: "u1" }));
    const session = await loadSession();
    await expect(session.isAuthenticated()).resolves.toBe(false);
  });

  it.each([
    ["random text", "not-a-jwt"],
    ["two segments", "a.b"],
    ["non-JSON payload", `${base64url({ alg: "none" })}.${base64url("nope")}.sig`],
  ])("is false for a malformed token (%s)", async (_label, token) => {
    store.values.set("accessToken", token);
    const session = await loadSession();
    await expect(session.isAuthenticated()).resolves.toBe(false);
  });
});
