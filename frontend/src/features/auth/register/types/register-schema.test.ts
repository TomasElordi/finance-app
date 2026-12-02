import { describe, expect, it } from "vitest";
import { RegisterSchema } from "./register-schema";

const valid = { name: "Ana", email: "ana@example.com", password: "secret1", confirm_password: "secret1" };

describe("RegisterSchema", () => {
  it("accepts valid data", () => {
    expect(RegisterSchema.parse(valid)).toEqual(valid);
  });

  it("requires a name of at least 3 characters", () => {
    const result = RegisterSchema.safeParse({ ...valid, name: "Al" });
    expect(result.error?.flatten().fieldErrors.name).toEqual(["The name must have a minimum of 3 characters."]);
  });

  it("requires a valid email", () => {
    const result = RegisterSchema.safeParse({ ...valid, email: "nope" });
    expect(result.error?.flatten().fieldErrors.email).toEqual(["Invalid email."]);
  });

  it("requires 6+ characters for both passwords", () => {
    const result = RegisterSchema.safeParse({ ...valid, password: "123", confirm_password: "123" });
    const errors = result.error?.flatten().fieldErrors;
    expect(errors?.password).toEqual(["The password must have a minimum of 6 characters."]);
    expect(errors?.confirm_password).toEqual(["The confirm password must have a minimum of 6 characters."]);
  });

  it("does not compare the passwords itself (the action does)", () => {
    expect(RegisterSchema.safeParse({ ...valid, confirm_password: "different" }).success).toBe(true);
  });
});
