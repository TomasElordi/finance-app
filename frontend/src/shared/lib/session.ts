import { cookies } from "next/headers";
import { AuthResponse } from "@/src/features/auth/shared/types/auth-response";
import {
  cookieOptions,
  SESSION_COOKIES,
  sessionCookies,
  tokenSecondsLeft,
} from "./session-tokens";

export const session = {
  // Login and register: access token, refresh token and the name shown in the sidebar.
  async setTokens(auth: AuthResponse) {
    const store = await cookies();
    for (const [name, value] of sessionCookies(auth)) {
      store.set(name, value, cookieOptions());
    }
  },
  async getAccessToken() {
    const store = await cookies();
    return store.get(SESSION_COOKIES.ACCESS_TOKEN)?.value ?? null;
  },
  async getRefreshToken() {
    const store = await cookies();
    return store.get(SESSION_COOKIES.REFRESH_TOKEN)?.value ?? null;
  },
  async getUserName() {
    const store = await cookies();
    return store.get(SESSION_COOKIES.USER_NAME)?.value ?? null;
  },

  async clear() {
    const store = await cookies();
    store.delete(SESSION_COOKIES.ACCESS_TOKEN);
    store.delete(SESSION_COOKIES.REFRESH_TOKEN);
    store.delete(SESSION_COOKIES.USER_NAME);
  },

  async isAuthenticated(): Promise<boolean> {
    return tokenSecondsLeft(await this.getAccessToken()) > 0;
  },
};
