import { createHash } from "node:crypto";
import { cacheTag } from "next/cache";
import { headers as requestHeaders } from "next/headers";
import { redirect } from "next/navigation";
import { apiBaseUrl, clientIpForwardSecret } from "./envs";
import { ApiResponse } from "../types/api";
import { session } from "./session";
import { SESSION_EXPIRED_LOGIN } from "./redirect";

// What a server action gets when the API rejects the session's access token (revoked by
// "close all sessions" or a password change). Actions already show `message` on failure.
export const SESSION_EXPIRED_MESSAGE = "Tu sesión expiró. Volvé a iniciar sesión.";

interface FetchOptions extends RequestInit {
  auth?: boolean;
  // Pass on the visitor's address (see clientIpHeaders). Only from server actions:
  // it reads the incoming request's headers, which "use cache" functions can't.
  forwardClientIp?: boolean;
}

// The visitor's address as the hosting platform reports it (Vercel sets x-real-ip and
// x-forwarded-for itself), sent with the shared secret so the API can trust it.
export async function clientIpHeaders(): Promise<Record<string, string>> {
  if (!clientIpForwardSecret) return {};
  const incoming = await requestHeaders();
  const ip =
    incoming.get("x-real-ip")?.trim() ||
    incoming.get("x-forwarded-for")?.split(",")[0]?.trim();
  if (!ip) return {};
  return { "X-Client-Ip": ip, "X-Client-Ip-Secret": clientIpForwardSecret };
}

export async function serverFetch<T>(
  path: string,
  options: FetchOptions = {},
): Promise<T> {
  const { status, body, authorized } = await apiRequest<T>(path, options);
  if (status === 401 && authorized) {
    return { success: false, message: SESSION_EXPIRED_MESSAGE, data: null } as T;
  }
  return body;
}

async function apiRequest<T>(
  path: string,
  options: FetchOptions,
): Promise<{ status: number; body: T; authorized: boolean }> {
  const { auth = true, forwardClientIp = false, headers: customHeaders, ...rest } = options;

  const headers: Record<string, string> = {
    "Content-Type": "application/json",
    ...(customHeaders as Record<string, string>),
    ...(forwardClientIp ? await clientIpHeaders() : {}),
  };

  if (auth) {
    const token = await session.getAccessToken();

    if (!token) throw new Error("No autorizado");
    headers["Authorization"] = `Bearer ${token}`;
  }

  const res = await fetch(`${apiBaseUrl}${path}`, {
    ...rest,
    headers,
  });

  const authorized = "Authorization" in headers;
  // The body of a rejected token isn't read: callers only need to know it happened.
  if (res.status === 401 && authorized) return { status: 401, body: null as T, authorized };

  const text = await res.text();
  return { status: res.status, body: (text ? JSON.parse(text) : null) as T, authorized };
}

// Cache tag shared by everything fetched with one access token, so logging out can
// expire it: otherwise a revoked token could keep reading cached data. Hashed so the
// token itself never ends up in a cache key listing.
export function sessionCacheTag(token: string): string {
  return `session:${createHash("sha256").update(token).digest("hex").slice(0, 32)}`;
}

// For cached data fetchers: throws instead of returning a fallback so that
// failures aren't cached as "no data" and reach the error boundary. A rejected token
// (revoked before it expired) sends the user to the login instead, which renews the session
// if its refresh token still works. redirect() throws, so nothing is cached.
// Must be called inside a "use cache" function (it tags that cache entry).
export async function fetchApiData<T>(path: string, token: string): Promise<T> {
  cacheTag(sessionCacheTag(token));
  const { status, body: response } = await apiRequest<ApiResponse<T>>(path, {
    auth: false,
    headers: { Authorization: `Bearer ${token}` },
  });
  if (status === 401) redirect(SESSION_EXPIRED_LOGIN);
  if (!response?.success) {
    throw new Error(`GET ${path} failed: ${response?.message ?? "empty response"}`);
  }
  return response.data;
}
