import { describe, expect, it } from "vitest";
import { ChangePasswordSchema } from "./change-password-schema";

const valid = { currentPassword: "old-password", newPassword: "new-password", confirmPassword: "new-password" };

function errors(input: object) {
  const result = ChangePasswordSchema.safeParse(input);
  return result.success ? {} : result.error.flatten().fieldErrors;
}

describe("ChangePasswordSchema", () => {
  it("accepts a valid change", () => {
    expect(ChangePasswordSchema.safeParse(valid).success).toBe(true);
  });

  it("requires the current password", () => {
    expect(errors({ ...valid, currentPassword: "" }).currentPassword).toEqual(["Ingresá tu contraseña actual."]);
  });

  it("accepts 8 and 100 characters, rejects 7 and 101", () => {
    for (const length of [8, 100]) {
      const pw = "a".repeat(length);
      expect(ChangePasswordSchema.safeParse({ ...valid, newPassword: pw, confirmPassword: pw }).success).toBe(true);
    }
    for (const length of [7, 101]) {
      const pw = "a".repeat(length);
      expect(errors({ ...valid, newPassword: pw, confirmPassword: pw }).newPassword).toHaveLength(1);
    }
  });

  it("rejects a confirmation that doesn't match", () => {
    expect(errors({ ...valid, confirmPassword: "something-else" }).confirmPassword).toEqual([
      "Las contraseñas no coinciden.",
    ]);
  });

  it("rejects a new password equal to the current one", () => {
    expect(errors({ currentPassword: "same-password", newPassword: "same-password", confirmPassword: "same-password" }).newPassword).toEqual([
      "La contraseña nueva tiene que ser distinta de la actual.",
    ]);
  });
});
