import { z } from "zod";

// A credit card: its statement for a month is paid on dueDay from a cash account.
export interface CreditCard {
  id: string;
  name: string;
  closingDay: number;
  dueDay: number;
  paymentAccountId: string;
  paymentAccountName: string;
  // Optional Liability account its purchases are booked against: a payment to it marks the
  // month's statement as paid.
  liabilityAccountId: string | null;
  liabilityAccountName: string | null;
}

const day = (label: string) =>
  z
    .union([z.string().trim().min(1), z.number()], { message: `El día de ${label} es requerido` })
    .pipe(z.coerce.number())
    .refine((v) => Number.isInteger(v) && v >= 1 && v <= 31, `El día de ${label} tiene que estar entre 1 y 31`);

const optionalId = z
  .string()
  .nullish()
  .transform((v) => (v ? v : null))
  .pipe(z.uuid({ message: "Cuenta inválida" }).nullable());

export const CreditCardSchema = z.object({
  id: optionalId,
  name: z.string({ message: "El nombre es requerido" }).trim().min(1, "El nombre es requerido").max(100, "Máximo 100 caracteres"),
  closingDay: day("cierre"),
  dueDay: day("vencimiento"),
  paymentAccountId: z.uuid({ message: "Elegí la cuenta con la que pagás la tarjeta" }),
  liabilityAccountId: optionalId,
});
