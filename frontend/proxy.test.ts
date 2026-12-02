import { beforeEach, describe, expect, it, vi } from "vitest";
import { NextRequest } from "next/server";

vi.mock("./src/shared/lib/session", () => ({ session: { isAuthenticated: vi.fn() } }));

import { session } from "./src/shared/lib/session";
import { PAGES, PROTECTED_PAGES } from "./src/shared/lib/pages";
import { config, proxy } from "./proxy";

const ORIGIN = "http://localhost:3000";

function signedIn(value: boolean) {
  vi.mocked(session.isAuthenticated).mockResolvedValue(value);
}

async function run(path: string) {
  return proxy(new NextRequest(new URL(path, ORIGIN)));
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
  vi.mocked(session.isAuthenticated).mockReset();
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
