import { describe, expect, it } from "vitest";
import { CreateAccountSchema, CreateRubroSchema, NEW_RUBRO, RubroNameSchema } from "./create-account-schema";
import { NatureType } from "./account";

const GROUP = "0b0e7c1a-3d4f-4a8e-9b1c-2d3e4f5a6b7c";

describe("CreateAccountSchema", () => {
  it.each([0, 1, 2, 3, 4])("accepts nature %s", (nature) => {
    expect(CreateAccountSchema.parse({ name: "Caja", nature, group: GROUP })).toMatchObject({ name: "Caja", nature, group: GROUP });
  });

  it("coerces the nature sent by the form as a string and trims the name", () => {
    expect(CreateAccountSchema.parse({ name: " Caja ", nature: "3", group: GROUP })).toMatchObject({
      name: "Caja",
      nature: NatureType.Income,
    });
  });

  it("requires a name", () => {
    const result = CreateAccountSchema.safeParse({ name: "", nature: "0", group: GROUP });
    expect(result.success).toBe(false);
    expect(result.error?.flatten().fieldErrors.name).toEqual(["El nombre es requerido"]);
  });

  it("requires a rubro", () => {
    const result = CreateAccountSchema.safeParse({ name: "Caja", nature: "0", group: null });
    expect(result.success).toBe(false);
    expect(result.error?.flatten().fieldErrors.group).toEqual(["Elegí un rubro"]);
  });

  it("rejects a rubro that is neither an id nor a new one", () => {
    const result = CreateAccountSchema.safeParse({ name: "Caja", nature: "0", group: "../account" });
    expect(result.success).toBe(false);
    expect(result.error?.flatten().fieldErrors.group).toEqual(["Elegí un rubro"]);
  });

  it("requires the new rubro's name when creating one", () => {
    const result = CreateAccountSchema.safeParse({ name: "Carnicería", nature: "4", group: NEW_RUBRO, newGroupName: " " });
    expect(result.success).toBe(false);
    expect(result.error?.flatten().fieldErrors.newGroupName).toEqual(["El nombre es requerido"]);
    expect(CreateAccountSchema.safeParse({ name: "Carnicería", nature: "4", group: NEW_RUBRO, newGroupName: "Alimentos" }).success).toBe(true);
  });

  it.each(["5", "-1", "1.5", "abc", "Asset"])("rejects nature %j", (nature) => {
    const result = CreateAccountSchema.safeParse({ name: "Caja", nature, group: GROUP });
    expect(result.success).toBe(false);
    expect(result.error?.flatten().fieldErrors.nature?.[0]).toBeDefined();
  });

  // z.coerce.number() turns null (field missing from the FormData) and "" (empty
  // select) into 0, which is NatureType.Asset, so the account is silently created
  // as an asset instead of failing validation.
  it("rejects a missing nature instead of defaulting it to Asset (0)", () => {
    expect(CreateAccountSchema.safeParse({ name: "Caja", nature: null, group: GROUP }).success).toBe(false);
    expect(CreateAccountSchema.safeParse({ name: "Caja", nature: "", group: GROUP }).success).toBe(false);
  });
});

describe("RubroNameSchema", () => {
  it("trims and accepts up to 100 characters", () => {
    expect(RubroNameSchema.parse("  Alimentos ")).toBe("Alimentos");
    expect(RubroNameSchema.safeParse("a".repeat(100)).success).toBe(true);
    expect(RubroNameSchema.safeParse("a".repeat(101)).success).toBe(false);
  });

  it.each(["", "   ", null])("rejects %j", (name) => {
    expect(RubroNameSchema.safeParse(name).success).toBe(false);
  });
});

describe("CreateRubroSchema", () => {
  it("needs a valid nature", () => {
    expect(CreateRubroSchema.safeParse({ name: "Alimentos", nature: "4" }).success).toBe(true);
    expect(CreateRubroSchema.safeParse({ name: "Alimentos", nature: "" }).success).toBe(false);
  });
});
