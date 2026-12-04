import { updateTag } from "next/cache";
import { redirect } from "next/navigation";
import { sessionCacheTag } from "@/src/shared/lib/api";
import { session } from "@/src/shared/lib/session";
import { LoginNotice, loginNoticeUrl } from "../types/login-notice";

// After the API closed every session: drop this browser's cookies and cached data, and
// go to the login with a note saying why.
export async function endLocalSession(token: string | null, notice: LoginNotice): Promise<never> {
  if (token) updateTag(sessionCacheTag(token));
  await session.clear();
  redirect(loginNoticeUrl(notice));
}
