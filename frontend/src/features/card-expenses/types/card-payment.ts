import { z } from "zod";

// A card's statement for a month and what registering its payment would book.
export interface CardStatementPayment {
  cardId: string;
  cardName: string;
  year: number;
  month: number;
  dueDate: string;
  // Expenses and taxes minus credits, everyone's items included.
  total: number;
  paymentAccountId: string;
  paymentAccountName: string;
  liabilityAccountId: string | null;
  // Marked paid by hand, registered with an entry, or paid against the liability account.
  paid: boolean;
  paidByLiability: boolean;
  // The entry the payment was registered with.
  entryId: string | null;
  // The user's own items per expense account (negative when credits exceed expenses).
  lines: { accountId: string; accountName: string; amount: number }[];
  // Items without an account or of other people: they go to the account picked when paying.
  unassigned: number;
}

const optionalId = z
  .string()
  .nullish()
  .transform((v) => (v ? v : null))
  .pipe(z.uuid({ message: "Elegí la cuenta para los ítems sin cuenta" }).nullable());

export const RegisterCardPaymentSchema = z.object({
  cardId: z.uuid({ message: "Tarjeta inválida" }),
  year: z.coerce.number().int().min(2000).max(2100),
  month: z.coerce.number().int().min(1).max(12),
  date: z
    .string({ message: "La fecha es requerida" })
    .regex(/^\d{4}-\d{2}-\d{2}$/, "La fecha es requerida"),
  paymentAccountId: z.uuid({ message: "Elegí la cuenta con la que pagás" }),
  unassignedAccountId: optionalId,
});
