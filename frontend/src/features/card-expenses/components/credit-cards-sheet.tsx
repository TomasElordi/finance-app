"use client";

import { useActionState, useCallback, useEffect, useState, useTransition } from "react";
import { Pencil, Settings2, Trash2 } from "lucide-react";
import { Account } from "@/src/features/accounts/types/account";
import AccountSelectItems from "@/src/features/accounts/components/account-select-items";
import { ActionState } from "@/src/shared/types/action-state";
import AlertConfirm from "@/src/shared/components/alert-confirm";
import { Sheet, SheetContent, SheetDescription, SheetHeader, SheetTitle, SheetTrigger } from "@/src/shared/components/ui/sheet";
import { Button } from "@/src/shared/components/ui/button";
import { Input } from "@/src/shared/components/ui/input";
import { Field, FieldDescription, FieldLabel } from "@/src/shared/components/ui/field";
import { Separator } from "@/src/shared/components/ui/separator";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/src/shared/components/ui/select";
import { deleteCreditCardAction, saveCreditCardAction } from "../actions/credit-card-actions";
import { CreditCard } from "../types/credit-card";

const NONE = "none";
const idle: ActionState = { status: "idle" };

// The user's cards: when each statement is due and which cash account pays it, for the cash flow.
export default function CreditCardsSheet({ cards, accounts }: { cards: CreditCard[]; accounts: Account[] }) {
  const [open, setOpen] = useState(false);
  // The card being edited, "new" for a new one, or null for the list.
  const [editing, setEditing] = useState<CreditCard | "new" | null>(null);
  const backToList = useCallback(() => setEditing(null), []);

  return (
    <Sheet
      open={open}
      onOpenChange={(next) => {
        setOpen(next);
        if (next) setEditing(cards.length === 0 ? "new" : null);
      }}
    >
      <SheetTrigger asChild>
        <Button variant="outline">
          <Settings2 className="h-4 w-4" />
          Tarjetas
        </Button>
      </SheetTrigger>
      <SheetContent className="overflow-y-auto sm:max-w-md">
        <SheetHeader>
          <SheetTitle>Tarjetas</SheetTitle>
          <SheetDescription>
            El resumen de cada mes se proyecta en el flujo de caja el día de vencimiento, pagado desde la cuenta que
            elijas. La primera tarjeta se queda con los ítems ya cargados.
          </SheetDescription>
        </SheetHeader>
        {editing ? (
          <CreditCardForm
            key={editing === "new" ? "new" : editing.id}
            card={editing === "new" ? undefined : editing}
            accounts={accounts}
            onDone={backToList}
          />
        ) : (
          <div className="flex flex-col gap-3 p-4">
            {cards.length === 0 ? (
              <p className="text-sm text-muted-foreground">Todavía no cargaste tarjetas.</p>
            ) : (
              <div className="flex flex-col divide-y rounded-lg border">
                {cards.map((card) => (
                  <div key={card.id} className="flex items-center justify-between gap-2 px-3 py-2">
                    <div className="flex flex-col">
                      <span className="text-sm">{card.name}</span>
                      <span className="text-xs text-muted-foreground">
                        Cierra el {card.closingDay}, vence el {card.dueDay} · paga {card.paymentAccountName}
                      </span>
                    </div>
                    <div className="flex items-center gap-1">
                      <Button variant="ghost" size="icon-sm" aria-label={`Editar ${card.name}`} onClick={() => setEditing(card)}>
                        <Pencil className="h-4 w-4" />
                      </Button>
                      <DeleteCreditCardButton card={card} />
                    </div>
                  </div>
                ))}
              </div>
            )}
            <Button onClick={() => setEditing("new")}>Nueva tarjeta</Button>
          </div>
        )}
      </SheetContent>
    </Sheet>
  );
}

function CreditCardForm({ card, accounts, onDone }: { card?: CreditCard; accounts: Account[]; onDone: () => void }) {
  const [state, formAction, pending] = useActionState(saveCreditCardAction, idle);
  const [liability, setLiability] = useState(card?.liabilityAccountId ?? NONE);
  // Back to the list once it's saved.
  useEffect(() => {
    if (state.status === "success") onDone();
  }, [state, onDone]);
  const error = state.status === "error" ? state.message : undefined;

  const active = accounts.filter((a) => !a.archived);
  const liabilities = active.filter((a) => a.nature === "Liability");
  const assets = active.filter((a) => a.nature === "Asset");

  return (
    <form action={formAction} className="flex flex-col gap-4 p-4">
      {card && <input type="hidden" name="id" value={card.id} />}
      <Field>
        <FieldLabel htmlFor="card-name">Nombre</FieldLabel>
        <Input id="card-name" name="name" defaultValue={card?.name} placeholder="Ej: Visa BBVA" required maxLength={100} />
      </Field>
      <div className="grid grid-cols-2 gap-3">
        <Field>
          <FieldLabel htmlFor="card-closing">Día de cierre</FieldLabel>
          <Input id="card-closing" name="closingDay" type="number" min={1} max={31} defaultValue={card?.closingDay} required />
        </Field>
        <Field>
          <FieldLabel htmlFor="card-due">Día de vencimiento</FieldLabel>
          <Input id="card-due" name="dueDay" type="number" min={1} max={31} defaultValue={card?.dueDay} required />
        </Field>
      </div>
      <Field>
        <FieldLabel>Se paga desde</FieldLabel>
        <Select name="paymentAccountId" defaultValue={card?.paymentAccountId}>
          <SelectTrigger className="w-full">
            <SelectValue placeholder="Elegí una cuenta" />
          </SelectTrigger>
          <SelectContent>
            <AccountSelectItems accounts={assets} selected={card?.paymentAccountId} />
          </SelectContent>
        </Select>
        <FieldDescription>Una cuenta de un rubro marcado como Disponibilidades.</FieldDescription>
      </Field>
      <Field>
        <FieldLabel>Cuenta de pasivo (opcional)</FieldLabel>
        <input type="hidden" name="liabilityAccountId" value={liability === NONE ? "" : liability} />
        <Select value={liability} onValueChange={setLiability}>
          <SelectTrigger className="w-full">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            <SelectItem value={NONE}>Ninguna</SelectItem>
            <AccountSelectItems accounts={liabilities} selected={card?.liabilityAccountId ?? undefined} />
          </SelectContent>
        </Select>
        <FieldDescription>
          Si cargás las compras contra un pasivo, un pago a esa cuenta en el mes marca el resumen como pagado.
        </FieldDescription>
      </Field>
      {error && <FieldDescription className="text-destructive">{error}</FieldDescription>}
      <Separator />
      <div className="flex gap-2">
        <Button type="button" variant="outline" onClick={onDone}>
          Volver
        </Button>
        <Button type="submit" className="flex-1" disabled={pending}>
          {pending ? "Guardando..." : "Guardar"}
        </Button>
      </div>
    </form>
  );
}

function DeleteCreditCardButton({ card }: { card: CreditCard }) {
  const [open, setOpen] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [isPending, startTransition] = useTransition();

  function run() {
    setOpen(false);
    startTransition(async () => {
      const result = await deleteCreditCardAction(card.id);
      setError(result.status === "error" ? result.message : null);
    });
  }

  return (
    <>
      <AlertConfirm
        title={`¿Borrar la tarjeta ${card.name}?`}
        description="Sus ítems quedan cargados, sin tarjeta, y dejan de proyectarse en el flujo de caja."
        confirmText="Borrar"
        open={open}
        onConfirm={run}
        onCancel={() => setOpen(false)}
      />
      <span title={error ?? "Borrar"}>
        <Button variant="ghost" size="icon-sm" aria-label={`Borrar ${card.name}`} disabled={isPending} onClick={() => setOpen(true)}>
          <Trash2 className="h-4 w-4" />
        </Button>
      </span>
    </>
  );
}
