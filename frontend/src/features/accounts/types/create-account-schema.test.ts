import { describe, expect, it } from "vitest";
import { CreateAccountSchema } from "./create-account-schema";
import { NatureType } from "./account";

describe("CreateAccountSchema", () => {
  it.each([0, 1, 2, 3, 4])("accepts nature %s", (nature) => {
    expect(CreateAccountSchema.parse({ name: "Caja", nature })).toEqual({ name: "Caja", nature });
  });

  it("coerces the nature sent by the form as a string", () => {
    expect(CreateAccountSchema.parse({ name: "Caja", nature: "3" })).toEqual({
      name: "Caja",
      nature: NatureType.Income,
    });
  });

  it("requires a name", () => {
    const result = CreateAccountSchema.safeParse({ name: "", nature: "0" });
    expect(result.success).toBe(false);
    expect(result.error?.flatten().fieldErrors.name).toEqual(["El nombre es requerido"]);
  });

  it.each(["5", "-1", "1.5", "abc", "Asset"])("rejects nature %j", (nature) => {
    const result = CreateAccountSchema.safeParse({ name: "Caja", nature });
    expect(result.success).toBe(false);
    expect(result.error?.flatten().fieldErrors.nature?.[0]).toBeDefined();
  });

  // z.coerce.number() turns null (field missing from the FormData) and "" (empty
  // select) into 0, which is NatureType.Asset, so the account is silently created
  // as an asset instead of failing validation.
  it.skip("BUG: rejects a missing nature instead of defaulting it to Asset (0)", () => {
    expect(CreateAccountSchema.safeParse({ name: "Caja", nature: null }).success).toBe(false);
    expect(CreateAccountSchema.safeParse({ name: "Caja", nature: "" }).success).toBe(false);
  });
});
