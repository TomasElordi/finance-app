import { describe, expect, it } from "vitest";
import { inviteCodeStatus } from "./invite";

const now = new Date("2026-12-02T12:00:00Z");

describe("inviteCodeStatus", () => {
  it("is expired when the expiry is in the past or right now", () => {
    expect(inviteCodeStatus("2026-12-02T11:59:00Z", now)).toEqual({ expired: true });
    expect(inviteCodeStatus("2026-12-02T12:00:00Z", now)).toEqual({ expired: true });
  });

  it("treats an unparseable date as expired", () => {
    expect(inviteCodeStatus("not a date", now)).toEqual({ expired: true });
  });

  it("shows the day and time when it's still valid", () => {
    const status = inviteCodeStatus("2026-12-09T12:00:00Z", now);
    expect(status.expired).toBe(false);
    if (!status.expired) expect(status.label).toMatch(/^Vence el \d{1,2}\/\d{1,2} a las \d{2}:\d{2}$/);
  });
});
