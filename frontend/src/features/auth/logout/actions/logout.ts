"use server";

import { session } from "@/src/shared/lib/session";
import { PAGES } from "@/src/shared/lib/pages";
import { serverFetch, sessionCacheTag } from "@/src/shared/lib/api";
import { redirect } from "next/navigation";
import { updateTag } from "next/cache";

export async function logoutAction() {
  const token = await session.getAccessToken();
  if (token) {
    // Revoke the token in the API, so a copy of it stops working too, and drop the
    // data cached with it. A failure here still logs the user out locally.
    // The refresh token goes too, so this session can't be renewed; other devices stay signed in.
    const refreshToken = await session.getRefreshToken();
    try {
      await serverFetch("/auth/logout", {
        method: "POST",
        body: JSON.stringify({ refreshToken }),
      });
    } catch (error) {
      console.log("logout: API revoke failed", error);
    }
    updateTag(sessionCacheTag(token));
  }
  await session.clear();
  redirect(PAGES.LOGIN);
}
