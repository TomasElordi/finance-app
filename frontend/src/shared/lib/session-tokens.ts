import { decodeJwt } from "jose";
import { apiBaseUrl, clientIpForwardSecret } from "./envs";
import { ApiResponse } from "../types/api";
import { AuthResponse } from "@/src/features/auth/shared/types/auth-response";

// Pure helpers shared by `session` (cookies() from next/headers) and the proxy, which
// reads and writes cookies on the request and response instead.

export const SESSION_COOKIES = {
  ACCESS_TOKEN: "accessToken",
  REFRESH_TOKEN: "refreshToken",
  USER_NAME: "userName",
} as const;

// Same as the API's refresh token lifetime. The access token inside its cookie expires much
// sooner (15 minutes); the proxy renews it with the refresh token.
export const SESSION_MAX_AGE = 60 * 60 * 24 * 30;

// The proxy renews the access token when it has less than this left. Renewing while it is
// still valid means a request that loses a race with a parallel refresh can go on with the
// old token instead of logging the user out.
export const REFRESH_BEFORE_SECONDS = 5 * 60;

export function cookieOptions() {
  return {
    httpOnly: true,
    secure: process.env.NODE_ENV === "production",
    sameSite: "lax" as const,
    maxAge: SESSION_MAX_AGE,
  };
}

// The cookies a fresh login, register or refresh leaves.
export function sessionCookies(auth: AuthResponse): [name: string, value: string][] {
  return [
    [SESSION_COOKIES.ACCESS_TOKEN, auth.accessToken],
    [SESSION_COOKIES.REFRESH_TOKEN, auth.refreshToken],
    [SESSION_COOKIES.USER_NAME, auth.user.name],
  ];
}

// Seconds until the access token expires; 0 when it is missing, expired or malformed.
// The signature isn't checked here: the API does that on every request.
export function tokenSecondsLeft(token: string | null | undefined, now = Date.now()): number {
  if (!token) return 0;
  try {
    const { exp } = decodeJwt(token);
    if (!exp) return 0;
    return Math.max(0, exp - now / 1000);
  } catch {
    return 0;
  }
}

// The visitor's address from the incoming request, sent with the shared secret so the API's
// per-address limit on /auth/refresh counts each visitor (like clientIpHeaders in api.ts,
// which reads next/headers and so can't run in the proxy).
export function forwardedIpHeaders(incoming: Headers): Record<string, string> {
  if (!clientIpForwardSecret) return {};
  const ip =
    incoming.get("x-real-ip")?.trim() ||
    incoming.get("x-forwarded-for")?.split(",")[0]?.trim();
  if (!ip) return {};
  return { "X-Client-Ip": ip, "X-Client-Ip-Secret": clientIpForwardSecret };
}

// Trades the refresh token for a new pair. Null when the API refuses it (used, expired,
// sessions closed) or can't be reached: the caller decides what that means.
export async function refreshTokens(
  refreshToken: string,
  extraHeaders: Record<string, string> = {},
): Promise<AuthResponse | null> {
  try {
    const res = await fetch(`${apiBaseUrl}/auth/refresh`, {
      method: "POST",
      headers: { "Content-Type": "application/json", ...extraHeaders },
      body: JSON.stringify({ refreshToken }),
      cache: "no-store",
    });
    if (!res.ok) return null;
    const body = (await res.json()) as ApiResponse<AuthResponse> | null;
    return body?.success && body.data?.accessToken && body.data.refreshToken ? body.data : null;
  } catch {
    return null;
  }
}
