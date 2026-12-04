import { z } from "zod";

// Same limits as the API (8 to 100 characters).
export const ChangePasswordSchema = z
  .object({
    currentPassword: z.string().min(1, "Ingresá tu contraseña actual."),
    newPassword: z
      .string()
      .min(8, "La contraseña nueva tiene que tener al menos 8 caracteres.")
      .max(100, "La contraseña nueva puede tener hasta 100 caracteres."),
    confirmPassword: z.string(),
  })
  .refine((data) => data.confirmPassword === data.newPassword, {
    message: "Las contraseñas no coinciden.",
    path: ["confirmPassword"],
  })
  .refine((data) => data.newPassword !== data.currentPassword, {
    message: "La contraseña nueva tiene que ser distinta de la actual.",
    path: ["newPassword"],
  });

type ChangePasswordErrors = Partial<
  Record<keyof z.infer<typeof ChangePasswordSchema>, string>
>;

export type ChangePasswordActionState =
  | { status: "idle" }
  | { status: "error"; message: string; errors: ChangePasswordErrors };
