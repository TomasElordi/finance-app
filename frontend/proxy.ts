import { NextRequest, NextResponse } from "next/server";
import {
  AUTH_PAGES,
  Page,
  PAGES,
  PROTECTED_PAGES,
} from "./src/shared/lib/pages";
import { NEXT_PARAM, safeNextPath, withNext } from "./src/shared/lib/redirect";
import {
  cookieOptions,
  REFRESH_BEFORE_SECONDS,
  refreshTokens,
  SESSION_COOKIES,
  forwardedIpHeaders,
  sessionCookies,
  tokenSecondsLeft,
} from "./src/shared/lib/session-tokens";

export async function proxy(request: NextRequest) {
  const { pathname, search } = request.nextUrl;
  const isAuth = AUTH_PAGES.has(pathname as Page);
  const isProtected = PROTECTED_PAGES.has(pathname as Page);

  const secondsLeft = tokenSecondsLeft(request.cookies.get(SESSION_COOKIES.ACCESS_TOKEN)?.value);
  let authenticated = secondsLeft > 0;

  // Access tokens last 15 minutes: renew them on protected pages (and the server actions
  // posted to them) before they run out. The new cookies go both to the browser and to this
  // request, so the page rendered now already uses the new token. If the refresh fails, the
  // cookies are left alone: a parallel request may have just renewed them, and an expired
  // session ends up at the login anyway.
  let renewed: [string, string][] = [];
  const refreshToken = request.cookies.get(SESSION_COOKIES.REFRESH_TOKEN)?.value;
  if (isProtected && refreshToken && secondsLeft < REFRESH_BEFORE_SECONDS) {
    const auth = await refreshTokens(refreshToken, forwardedIpHeaders(request.headers));
    if (auth) {
      renewed = sessionCookies(auth);
      for (const [name, value] of renewed) request.cookies.set(name, value);
      authenticated = true;
    }
  }

  return withCookies(route(), renewed);

  function route() {
    if (isAuth && authenticated) {
      const next = safeNextPath(request.nextUrl.searchParams.get(NEXT_PARAM));
      return NextResponse.redirect(new URL(next, request.url));
    }

    if (isProtected && !authenticated) {
      // Remember where the user was going (e.g. an invite link) to return after login.
      return NextResponse.redirect(new URL(withNext(PAGES.LOGIN, pathname + search), request.url));
    }

    if (!isAuth && !isProtected) {
      return NextResponse.redirect(new URL(PAGES.LOGIN, request.url));
    }

    // Forwarding the request headers carries the renewed cookies to the render.
    return renewed.length > 0
      ? NextResponse.next({ request: { headers: request.headers } })
      : NextResponse.next();
  }
}

function withCookies(response: NextResponse, cookies: [string, string][]) {
  for (const [name, value] of cookies) response.cookies.set(name, value, cookieOptions());
  return response;
}

export const config = {
  matcher: ["/((?!api|_next/static|_next/image|.*\\.png$).*)"],
};
