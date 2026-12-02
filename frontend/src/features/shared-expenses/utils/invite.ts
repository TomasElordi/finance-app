// How to show an invite code's expiry: the API sends it as an ISO date (UTC).
export type InviteCodeStatus = { expired: true } | { expired: false; label: string };

export function inviteCodeStatus(expiresAt: string, now: Date = new Date()): InviteCodeStatus {
  const expires = new Date(expiresAt);
  if (Number.isNaN(expires.getTime()) || expires.getTime() <= now.getTime()) return { expired: true };
  const date = expires.toLocaleDateString("es-AR", { day: "2-digit", month: "2-digit" });
  const time = expires.toLocaleTimeString("es-AR", { hour: "2-digit", minute: "2-digit", hour12: false });
  return { expired: false, label: `Vence el ${date} a las ${time}` };
}
