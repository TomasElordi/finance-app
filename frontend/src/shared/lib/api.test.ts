import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("./envs", () => ({ apiBaseUrl: "https://api.test", accessTokenMaxAge: 86400 }));
vi.mock("./session", () => ({ session: { getAccessToken: vi.fn() } }));
vi.mock("next/cache", () => ({ cacheTag: vi.fn() }));

import { cacheTag } from "next/cache";
import { session } from "./session";
import { apiFetch, fetchApiData, serverFetch, sessionCacheTag } from "./api";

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

  it("returns the parsed error body of a 401 instead of throwing, so callers can check `success`", async () => {
    getAccessToken.mockResolvedValue("expired");
    respond(JSON.stringify({ success: false, message: "Unauthorized" }), 401);
    await expect(serverFetch("/x")).resolves.toEqual({ success: false, message: "Unauthorized" });
  });

  it("returns null for a 401 with no body", async () => {
    getAccessToken.mockResolvedValue("expired");
    fetchMock.mockResolvedValueOnce(new Response(null, { status: 401 }));
    await expect(serverFetch("/x")).resolves.toBeNull();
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

  it("throws on an empty response instead of caching it as no data", async () => {
    fetchMock.mockResolvedValueOnce(new Response(null, { status: 204 }));
    await expect(fetchApiData("/account", "tok")).rejects.toThrow("GET /account failed: empty response");
  });
});

describe("apiFetch", () => {
  it("calls the same-origin /api proxy with JSON headers", async () => {
    respond(JSON.stringify({ ok: 1 }));
    await expect(apiFetch("/things", { headers: { "X-A": "b" } })).resolves.toEqual({ ok: 1 });
    const { url, headers } = lastCall();
    expect(url).toBe("/api/things");
    expect(headers).toEqual({ "Content-Type": "application/json", "X-A": "b" });
  });

  it("throws when the response is not ok", async () => {
    respond("{}", 500);
    await expect(apiFetch("/things")).rejects.toThrow("Error en la petición");
  });
});
