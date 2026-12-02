import { z } from "zod";
import { NatureType } from "./account";

export const CreateAccountSchema = z.object({
  name: z.string().min(1, "El nombre es requerido"),
  // Checked before coercing: Number("") and Number(null) are 0, which would silently
  // create an Asset when the field is missing.
  nature: z
    .union([z.string().trim().min(1), z.number()], { message: "Tipo inválido" })
    .pipe(z.coerce.number())
    .refine((v) => Object.values(NatureType).includes(v), {
      message: "Tipo inválido",
    }),
});
