import { z } from "zod";

const optionalId = z
  .string()
  .nullish()
  .transform((v) => (v ? v : null))
  .pipe(z.uuid({ message: "Cuenta inválida" }).nullable());

const isoDate = z
  .string({ message: "La fecha es requerida" })
  .regex(/^\d{4}-\d{2}-\d{2}$/, "La fecha es requerida");

const amount = z
  .union([z.string().trim().min(1), z.number()], { message: "El monto es requerido" })
  .pipe(z.coerce.number({ message: "Monto inválido" }))
  .refine((v) => Number.isFinite(v) && v > 0, "El monto debe ser mayor a cero")
  .refine((v) => Math.round(v * 100) === v * 100, "Máximo 2 decimales");

export const CashflowEventSchema = z.object({
  id: optionalId,
  date: isoDate,
  title: z.string({ message: "El título es requerido" }).trim().min(1, "El título es requerido").max(200, "Máximo 200 caracteres"),
  amount,
  type: z.enum(["Inflow", "Outflow"], { message: "Elegí si entra o sale" }),
  accountId: z.uuid({ message: "Elegí la cuenta de Disponibilidades" }),
  counterpartAccountId: optionalId,
  // Checkbox: "on" when checked, missing otherwise.
  repeats: z
    .union([z.literal("on"), z.literal("true"), z.boolean(), z.null(), z.undefined()])
    .transform((v) => v === "on" || v === "true" || v === true),
});

export const ConfirmEventSchema = z.object({
  id: z.uuid({ message: "Evento inválido" }),
  date: isoDate,
  counterpartAccountId: z.uuid({ message: "Elegí la cuenta de contrapartida" }),
});

// Empty removes the cushion.
export const CashCushionSchema = z
  .union([z.string().trim(), z.number(), z.null(), z.undefined()])
  .transform((v) => (v === "" || v === null || v === undefined ? null : Number(v)))
  .refine((v) => v === null || (Number.isFinite(v) && v >= 0), "El colchón no puede ser negativo")
  .refine((v) => v === null || Math.round(v * 100) === v * 100, "Máximo 2 decimales");

// Empty means "spread over the month".
export const ExpectedDaySchema = z
  .union([z.string().trim(), z.number(), z.null(), z.undefined()])
  .transform((v) => (v === "" || v === null || v === undefined ? null : Number(v)))
  .refine((v) => v === null || (Number.isInteger(v) && v >= 1 && v <= 31), "El día tiene que estar entre 1 y 31");
