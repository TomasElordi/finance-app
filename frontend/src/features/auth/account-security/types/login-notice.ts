// Shown on the login page after an action that closed the session on purpose.
export const LOGIN_NOTICE_PARAM = "notice";

export const LOGIN_NOTICES = {
  "password-changed": "Cambiaste tu contraseña. Ingresá con la nueva.",
  "sessions-closed": "Cerraste todas tus sesiones. Ingresá de nuevo.",
} as const;

export type LoginNotice = keyof typeof LOGIN_NOTICES;

export function loginNoticeUrl(notice: LoginNotice) {
  return `/login?${LOGIN_NOTICE_PARAM}=${notice}`;
}

export function loginNoticeMessage(value: string | null): string | null {
  return value !== null && Object.hasOwn(LOGIN_NOTICES, value)
    ? LOGIN_NOTICES[value as LoginNotice]
    : null;
}
