import { z } from "zod";
import { NatureType } from "./account";

// The rubro select's value for "create a new rubro with the name typed below".
export const NEW_RUBRO = "new";

const nature = z
  // Checked before coercing: Number("") and Number(null) are 0, which would silently
  // create an Asset when the field is missing.
  .union([z.string().trim().min(1), z.number()], { message: "Tipo inválido" })
  .pipe(z.coerce.number())
  .refine((v) => Object.values(NatureType).includes(v), {
    message: "Tipo inválido",
  });

export const RubroNameSchema = z
  .string({ message: "El nombre es requerido" })
  .trim()
  .min(1, "El nombre es requerido")
  .max(100, "Máximo 100 caracteres");

export const CreateAccountSchema = z
  .object({
    name: z.string({ message: "El nombre es requerido" }).trim().min(1, "El nombre es requerido").max(100, "Máximo 100 caracteres"),
    nature,
    // An existing rubro's id, or NEW_RUBRO.
    group: z.union([z.literal(NEW_RUBRO), z.uuid({ message: "Elegí un rubro" })], { message: "Elegí un rubro" }),
    newGroupName: z.string().nullish(),
  })
  .superRefine((data, ctx) => {
    if (data.group !== NEW_RUBRO) return;
    const result = RubroNameSchema.safeParse(data.newGroupName ?? "");
    if (!result.success)
      ctx.addIssue({ code: "custom", path: ["newGroupName"], message: result.error.issues[0].message });
  });

export const CreateRubroSchema = z.object({ name: RubroNameSchema, nature });
