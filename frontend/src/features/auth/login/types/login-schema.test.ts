import { describe, expect, it } from "vitest";
import { LoginSchema } from "./login-schema";

describe("LoginSchema", () => {
  it("accepts a valid email and a 6+ character password", () => {
    expect(LoginSchema.safeParse({ email: "ana@example.com", password: "123456" }).success).toBe(true);
  });

  it.each(["", "ana", "ana@", "@example.com", "ana example.com"])("rejects the email %j", (email) => {
    const result = LoginSchema.safeParse({ email, password: "123456" });
    expect(result.error?.flatten().fieldErrors.email).toEqual(["Invalid email."]);
  });

  it("rejects passwords shorter than 6 characters", () => {
    const result = LoginSchema.safeParse({ email: "ana@example.com", password: "12345" });
    expect(result.error?.flatten().fieldErrors.password).toEqual([
      "The password must have a minimum of 6 characters.",
    ]);
  });

  it("rejects missing fields (FormData.get returns null)", () => {
    const result = LoginSchema.safeParse({ email: null, password: null });
    const errors = result.error?.flatten().fieldErrors;
    expect(errors?.email).toBeDefined();
    expect(errors?.password).toBeDefined();
  });
});
