import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { NextRequest, NextResponse } from "next/server";

vi.mock("./src/shared/lib/envs", () => ({ apiBaseUrl: "https://api.test", clientIpForwardSecret: "secret-1" }));

import { PAGES, PROTECTED_PAGES } from "./src/shared/lib/pages";
import { config, proxy } from "./proxy";

const ORIGIN = "http://localhost:3000";
const fetchMock = vi.fn();
let cookies: Record<string, string> = {};

function jwt(secondsLeft: number) {
  const part = (value: object) => Buffer.from(JSON.stringify(value)).toString("base64url");
  return `${part({ alg: "HS256" })}.${part({ exp: Math.floor(Date.now() / 1000) + secondsLeft })}.sig`;
}

function signedIn(value: boolean) {
  cookies = value ? { accessToken: jwt(10 * 60) } : {};
}

async function run(path: string) {
  const request = new NextRequest(new URL(path, ORIGIN), { headers: { "x-real-ip": "203.0.113.7" } });
  for (const [name, value] of Object.entries(cookies)) request.cookies.set(name, value);
  return proxy(request);
}

function redirectTarget(res: Response) {
  expect(res.status).toBe(307);
  const url = new URL(res.headers.get("location")!);
  expect(url.origin).toBe(ORIGIN);
  return url.pathname + url.search;
}

function passesThrough(res: Response) {
  return res.headers.get("x-middleware-next") === "1" && !res.headers.has("location");
}

beforeEach(() => {
  cookies = {};
  fetchMock.mockReset();
  vi.stubGlobal("fetch", fetchMock);
});

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("proxy without a session", () => {
  beforeEach(() => signedIn(false));

  it.each([...PROTECTED_PAGES].filter((p) => p !== PAGES.HOME))("redirects %s to login, remembering where the user was going", async (page) => {
    const res = await run(page);
    expect(redirectTarget(res)).toBe(`/login?next=${encodeURIComponent(page)}`);
  });

  it("keeps the query string of the protected page in next", async () => {
    const res = await run("/shared-expenses?join=ABC123");
    expect(redirectTarget(res)).toBe(`/login?next=${encodeURIComponent("/shared-expenses?join=ABC123")}`);
  });

  it("redirects home to plain /login (next would be the default anyway)", async () => {
    expect(redirectTarget(await run("/home"))).toBe("/login");
  });

  it.each([PAGES.LOGIN, PAGES.REGISTER])("lets %s through", async (page) => {
    expect(passesThrough(await run(page))).toBe(true);
  });

  it.each(["/", "/unknown", "/admin", "/home/extra"])("sends unknown route %s to login", async (path) => {
    expect(redirectTarget(await run(path))).toBe("/login");
  });
});

describe("proxy with a valid session", () => {
  beforeEach(() => signedIn(true));

  it.each([...PROTECTED_PAGES])("lets %s through", async (page) => {
    expect(passesThrough(await run(page))).toBe(true);
  });

  it.each([PAGES.LOGIN, PAGES.REGISTER])("sends %s to home", async (page) => {
    expect(redirectTarget(await run(page))).toBe("/home");
  });

  it("sends an auth page to its safe next param", async () => {
    const next = encodeURIComponent("/shared-expenses?join=ABC123");
    expect(redirectTarget(await run(`/login?next=${next}`))).toBe("/shared-expenses?join=ABC123");
  });

  it.each(["https://evil.com", "//evil.com", "/\\evil.com", "/login"])(
    "ignores an unsafe next param (%s) and goes home",
    async (next) => {
      expect(redirectTarget(await run(`/login?next=${encodeURIComponent(next)}`))).toBe("/home");
    },
  );

  it("still sends unknown routes to login (which then bounces to home)", async () => {
    expect(redirectTarget(await run("/unknown"))).toBe("/login");
  });
});

describe("proxy renewing the access token", () => {
  const renewed = {
    accessToken: "renewed-access",
    refreshToken: "renewed-refresh",
    user: { id: "u1", name: "Ana", email: "ana@example.com" },
  };

  function apiAnswers(ok: boolean) {
    fetchMock.mockResolvedValue(
      ok
        ? Response.json({ success: true, message: "", data: renewed })
        : Response.json({ success: false, message: "Invalid", data: null }, { status: 400 }),
    );
  }

  function setCookie(res: NextResponse, name: string) {
    return res.cookies.get(name)?.value;
  }

  // What the page rendered after the proxy sees as its cookie header.
  function forwardedCookie(res: Response) {
    return res.headers.get("x-middleware-request-cookie") ?? "";
  }

  it("leaves a token with more than 5 minutes left alone", async () => {
    cookies = { accessToken: jwt(6 * 60), refreshToken: "refresh-1" };

    const res = await run(PAGES.HOME);

    expect(passesThrough(res)).toBe(true);
    expect(fetchMock).not.toHaveBeenCalled();
    expect(res.cookies.getAll()).toEqual([]);
  });

  it("renews a token about to expire, sets the cookies and forwards them to the page", async () => {
    cookies = { accessToken: jwt(60), refreshToken: "refresh-1" };
    apiAnswers(true);

    const res = await run(PAGES.HOME);

    expect(passesThrough(res)).toBe(true);
    expect(fetchMock).toHaveBeenCalledWith("https://api.test/auth/refresh", expect.objectContaining({
      method: "POST",
      body: JSON.stringify({ refreshToken: "refresh-1" }),
      headers: expect.objectContaining({ "X-Client-Ip": "203.0.113.7", "X-Client-Ip-Secret": "secret-1" }),
    }));
    expect(setCookie(res, "accessToken")).toBe("renewed-access");
    expect(setCookie(res, "refreshToken")).toBe("renewed-refresh");
    expect(setCookie(res, "userName")).toBe("Ana");
    expect(res.cookies.get("refreshToken")).toMatchObject({ httpOnly: true, sameSite: "lax" });
    expect(forwardedCookie(res)).toContain("accessToken=renewed-access");
  });

  it("renews an expired token instead of sending the user to login", async () => {
    cookies = { accessToken: jwt(-60), refreshToken: "refresh-1" };
    apiAnswers(true);

    const res = await run(PAGES.BUDGET);

    expect(passesThrough(res)).toBe(true);
    expect(setCookie(res, "accessToken")).toBe("renewed-access");
  });

  it("renews when only the refresh token is left", async () => {
    cookies = { refreshToken: "refresh-1" };
    apiAnswers(true);

    expect(passesThrough(await run(PAGES.HOME))).toBe(true);
  });

  it("keeps going with a still-valid token when the refresh fails (a parallel request won)", async () => {
    cookies = { accessToken: jwt(60), refreshToken: "refresh-1" };
    apiAnswers(false);

    const res = await run(PAGES.HOME);

    expect(passesThrough(res)).toBe(true);
    expect(res.cookies.getAll()).toEqual([]);
  });

  it("sends the user to login when the token expired and the refresh fails, without touching cookies", async () => {
    cookies = { accessToken: jwt(-60), refreshToken: "revoked" };
    apiAnswers(false);

    const res = await run(PAGES.HOME);

    expect(redirectTarget(res)).toBe("/login");
    expect(res.cookies.getAll()).toEqual([]);
  });

  it("sends the user to login when the API can't be reached and the token expired", async () => {
    cookies = { accessToken: jwt(-60), refreshToken: "refresh-1" };
    fetchMock.mockRejectedValue(new Error("down"));

    expect(redirectTarget(await run(PAGES.HOME))).toBe("/login");
  });

  it("doesn't refresh on the login page", async () => {
    cookies = { accessToken: jwt(-60), refreshToken: "refresh-1" };

    expect(passesThrough(await run(PAGES.LOGIN))).toBe(true);
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("doesn't refresh without a refresh token", async () => {
    cookies = { accessToken: jwt(60) };

    expect(passesThrough(await run(PAGES.HOME))).toBe(true);
    expect(fetchMock).not.toHaveBeenCalled();
  });
});

describe("proxy config", () => {
  // Next anchors the matcher to the full path.
  const matcher = new RegExp(`^${config.matcher[0]}$`);

  it.each(["/", "/home", "/login", "/shared-expenses"])("runs on page %s", (path) => {
    expect(matcher.test(path)).toBe(true);
  });

  it.each(["/api/auth", "/_next/static/chunk.js", "/_next/image", "/logo.png"])("skips %s", (path) => {
    expect(matcher.test(path)).toBe(false);
  });
});
