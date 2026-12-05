import { beforeEach, describe, expect, it, vi } from "vitest";

const envs = vi.hoisted(() => ({
  apiBaseUrl: "https://api.test",
  clientIpForwardSecret: undefined as string | undefined,
}));
vi.mock("./envs", () => envs);
const incoming = vi.hoisted(() => ({ value: new Headers() }));
vi.mock("next/headers", () => ({ headers: vi.fn(async () => incoming.value) }));
vi.mock("./session", () => ({ session: { getAccessToken: vi.fn() } }));
vi.mock("next/cache", () => ({ cacheTag: vi.fn() }));
vi.mock("next/navigation", () => ({
  redirect: vi.fn((to: string) => {
    throw new Error(`NEXT_REDIRECT ${to}`);
  }),
}));

import { cacheTag } from "next/cache";
import { session } from "./session";
import { redirect } from "next/navigation";
import { fetchApiData, serverFetch, SESSION_EXPIRED_MESSAGE, sessionCacheTag } from "./api";

const fetchMock = vi.fn<typeof fetch>();
const getAccessToken = vi.mocked(session.getAccessToken);

function respond(body: string, status = 200) {
  fetchMock.mockResolvedValueOnce(new Response(body || null, { status }));
}

function lastCall() {
  const [url, init] = fetchMock.mock.calls.at(-1)!;
  return { url, init: init!, headers: init!.headers as Record<string, string> };
}

beforeEach(() => {
  envs.clientIpForwardSecret = undefined;
  incoming.value = new Headers();
  fetchMock.mockReset();
  getAccessToken.mockReset();
  vi.mocked(cacheTag).mockReset();
  vi.stubGlobal("fetch", fetchMock);
});

describe("serverFetch", () => {
  it("calls the API base URL with the session token as a Bearer header", async () => {
    getAccessToken.mockResolvedValue("tok-123");
    respond(JSON.stringify({ success: true, data: 1 }));

    const result = await serverFetch("/account", { method: "POST", body: "{}" });

    expect(result).toEqual({ success: true, data: 1 });
    const { url, init, headers } = lastCall();
    expect(url).toBe("https://api.test/account");
    expect(init.method).toBe("POST");
    expect(init.body).toBe("{}");
    expect(headers).toEqual({ "Content-Type": "application/json", Authorization: "Bearer tok-123" });
  });

  it("sends the token by default (auth defaults to true)", async () => {
    getAccessToken.mockResolvedValue("tok");
    respond("{}");
    await serverFetch("/x");
    expect(getAccessToken).toHaveBeenCalledOnce();
    expect(lastCall().headers.Authorization).toBe("Bearer tok");
  });

  it("does not forward the `auth` option to fetch", async () => {
    getAccessToken.mockResolvedValue("tok");
    respond("{}");
    await serverFetch("/x", { auth: true });
    expect(lastCall().init).not.toHaveProperty("auth");
  });

  it("throws without calling the API when there is no session token", async () => {
    getAccessToken.mockResolvedValue(null);
    await expect(serverFetch("/account")).rejects.toThrow("No autorizado");
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("skips the session entirely with auth: false", async () => {
    respond("{}");
    await serverFetch("/auth/login", { auth: false, method: "POST" });
    expect(getAccessToken).not.toHaveBeenCalled();
    expect(lastCall().headers).not.toHaveProperty("Authorization");
  });

  it("merges custom headers, letting them override Content-Type", async () => {
    getAccessToken.mockResolvedValue("tok");
    respond("{}");
    await serverFetch("/x", { headers: { "X-Trace": "1", "Content-Type": "text/plain" } });
    expect(lastCall().headers).toEqual({
      "Content-Type": "text/plain",
      "X-Trace": "1",
      Authorization: "Bearer tok",
    });
  });

  it("never lets a caller-supplied Authorization header replace the session token", async () => {
    getAccessToken.mockResolvedValue("real");
    respond("{}");
    await serverFetch("/x", { headers: { Authorization: "Bearer forged" } });
    expect(lastCall().headers.Authorization).toBe("Bearer real");
  });

  it("returns null for an empty body (204 No Content)", async () => {
    getAccessToken.mockResolvedValue("tok");
    fetchMock.mockResolvedValueOnce(new Response(null, { status: 204 }));
    await expect(serverFetch("/x", { method: "DELETE" })).resolves.toBeNull();
  });

  it("answers a rejected token (401) with a failed response, so actions show it instead of reporting success", async () => {
    getAccessToken.mockResolvedValue("revoked");
    fetchMock.mockResolvedValueOnce(new Response(null, { status: 401 }));
    await expect(serverFetch("/x", { method: "POST" })).resolves.toEqual({
      success: false,
      message: SESSION_EXPIRED_MESSAGE,
      data: null,
    });
  });

  it("does the same whatever the body of the 401 is", async () => {
    getAccessToken.mockResolvedValue("revoked");
    respond("<html>Unauthorized</html>", 401);
    await expect(serverFetch("/x")).resolves.toMatchObject({ success: false, message: SESSION_EXPIRED_MESSAGE });
  });

  it("returns the body of a 401 to a call made without a token", async () => {
    respond(JSON.stringify({ success: false, message: "Unauthorized" }), 401);
    await expect(serverFetch("/auth/x", { auth: false })).resolves.toEqual({ success: false, message: "Unauthorized" });
  });

  it("rejects when the API answers with something that isn't JSON (e.g. a proxy error page)", async () => {
    getAccessToken.mockResolvedValue("tok");
    respond("<html>502 Bad Gateway</html>", 502);
    await expect(serverFetch("/x")).rejects.toThrow(SyntaxError);
  });

  it("rejects when the network request fails", async () => {
    getAccessToken.mockResolvedValue("tok");
    fetchMock.mockRejectedValueOnce(new TypeError("fetch failed"));
    await expect(serverFetch("/x")).rejects.toThrow("fetch failed");
  });
});

describe("sessionCacheTag", () => {
  it("is a stable, 32-hex-char hash prefixed with session:", () => {
    const tag = sessionCacheTag("tok-123");
    expect(tag).toMatch(/^session:[0-9a-f]{32}$/);
    expect(sessionCacheTag("tok-123")).toBe(tag);
  });

  it("never contains the token itself", () => {
    const token = "eyJhbGciOiJIUzI1NiJ9.payload.signature";
    expect(sessionCacheTag(token)).not.toContain(token);
    expect(sessionCacheTag(token)).not.toContain("payload");
  });

  it("differs between tokens", () => {
    expect(sessionCacheTag("a")).not.toBe(sessionCacheTag("b"));
  });
});

describe("fetchApiData", () => {
  it("tags the cache entry with the session tag and returns the data", async () => {
    respond(JSON.stringify({ success: true, message: "", data: [1, 2] }));
    await expect(fetchApiData("/account", "tok")).resolves.toEqual([1, 2]);
    expect(cacheTag).toHaveBeenCalledWith(sessionCacheTag("tok"));
  });

  it("authenticates with the given token, not the session cookie", async () => {
    respond(JSON.stringify({ success: true, message: "", data: null }));
    await fetchApiData("/account", "given-token");
    expect(getAccessToken).not.toHaveBeenCalled();
    expect(lastCall().headers.Authorization).toBe("Bearer given-token");
    expect(lastCall().url).toBe("https://api.test/account");
  });

  it("throws with the API message when the response is not successful", async () => {
    respond(JSON.stringify({ success: false, message: "boom", data: null }), 500);
    await expect(fetchApiData("/account", "tok")).rejects.toThrow("GET /account failed: boom");
  });

  it("sends the user to the login when the API rejects the token, without caching anything", async () => {
    fetchMock.mockResolvedValueOnce(new Response(null, { status: 401 }));
    await expect(fetchApiData("/account", "revoked")).rejects.toThrow("NEXT_REDIRECT /login?session=expired");
    expect(redirect).toHaveBeenCalledWith("/login?session=expired");
  });

  it("throws on an empty response instead of caching it as no data", async () => {
    fetchMock.mockResolvedValueOnce(new Response(null, { status: 204 }));
    await expect(fetchApiData("/account", "tok")).rejects.toThrow("GET /account failed: empty response");
  });
});


describe("serverFetch with forwardClientIp", () => {
  it("sends the visitor's address and the shared secret", async () => {
    envs.clientIpForwardSecret = "s3cret";
    incoming.value = new Headers({ "x-forwarded-for": "203.0.113.7, 10.0.0.1" });
    respond("{}");

    await serverFetch("/auth/login", { method: "POST", auth: false, forwardClientIp: true });

    expect(lastCall().headers).toMatchObject({ "X-Client-Ip": "203.0.113.7", "X-Client-Ip-Secret": "s3cret" });
  });

  it("prefers x-real-ip", async () => {
    envs.clientIpForwardSecret = "s3cret";
    incoming.value = new Headers({ "x-real-ip": "198.51.100.2", "x-forwarded-for": "203.0.113.7" });
    respond("{}");

    await serverFetch("/auth/login", { auth: false, forwardClientIp: true });

    expect(lastCall().headers["X-Client-Ip"]).toBe("198.51.100.2");
  });

  it("sends nothing extra without the secret", async () => {
    incoming.value = new Headers({ "x-real-ip": "198.51.100.2" });
    respond("{}");

    await serverFetch("/auth/login", { auth: false, forwardClientIp: true });

    expect(lastCall().headers).toEqual({ "Content-Type": "application/json" });
  });

  it("is off unless asked for", async () => {
    envs.clientIpForwardSecret = "s3cret";
    incoming.value = new Headers({ "x-real-ip": "198.51.100.2" });
    respond("{}");

    await serverFetch("/auth/login", { auth: false });

    expect(lastCall().headers).toEqual({ "Content-Type": "application/json" });
  });
});
