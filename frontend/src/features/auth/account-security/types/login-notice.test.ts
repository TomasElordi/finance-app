import { describe, expect, it } from "vitest";
import { loginNoticeMessage, loginNoticeUrl } from "./login-notice";

describe("login notices", () => {
  it("builds the login URL for a notice", () => {
    expect(loginNoticeUrl("password-changed")).toBe("/login?notice=password-changed");
  });

  it("returns the message for a known notice", () => {
    expect(loginNoticeMessage("sessions-closed")).toBe("Cerraste todas tus sesiones. Ingresá de nuevo.");
  });

  it.each([null, "", "unknown", "toString", "__proto__"])("ignores %s", (value) => {
    expect(loginNoticeMessage(value)).toBeNull();
  });
});
