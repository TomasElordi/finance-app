"use client";

import { useActionState, useState } from "react";
import { createAccountAction } from "@/src/features/accounts/actions/create-account";
import { CreateAccountActionState } from "@/src/features/accounts/types/create-account-action-state";
import { AccountGroup, NatureType } from "@/src/features/accounts/types/account";
import { NEW_RUBRO } from "@/src/features/accounts/types/create-account-schema";
import { NATURE_OPTIONS } from "../utils/nature";
import {
  Sheet,
  SheetContent,
  SheetHeader,
  SheetTitle,
  SheetTrigger,
} from "@/src/shared/components/ui/sheet";
import { Button } from "@/src/shared/components/ui/button";
import { Input } from "@/src/shared/components/ui/input";
import {
  Field,
  FieldDescription,
  FieldLabel,
} from "@/src/shared/components/ui/field";
import { Separator } from "@/src/shared/components/ui/separator";
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/src/shared/components/ui/select";

const initialState: CreateAccountActionState = { status: "idle" };

export default function CreateAccountSheet({ groups }: { groups: AccountGroup[] }) {
  const [open, setOpen] = useState(false);
  const [nature, setNature] = useState(String(NatureType.Asset));
  const [group, setGroup] = useState("");
  const [state, formAction, pending] = useActionState(
    createAccountAction,
    initialState,
  );

  // React to a new action result while rendering (instead of setState in an effect):
  // https://react.dev/learn/you-might-not-need-an-effect#adjusting-some-state-when-a-prop-changes
  const [handledState, setHandledState] = useState(state);
  if (state !== handledState) {
    setHandledState(state);
    if (state.status === "success") {
      setOpen(false);
    }
  }

  // Only rubros of the account's nature can hold it.
  const natureName = NatureType[Number(nature)];
  const rubros = groups
    .filter((g) => g.nature === natureName)
    .sort((a, b) => a.name.localeCompare(b.name, "es"));
  const selectedGroup = group === NEW_RUBRO || rubros.some((r) => r.id === group) ? group : "";

  const errors = state.status === "error" ? state.errors : {};

  return (
    <Sheet open={open} onOpenChange={setOpen}>
      <SheetTrigger asChild>
        <Button>Nueva cuenta</Button>
      </SheetTrigger>
      <SheetContent>
        <SheetHeader>
          <SheetTitle>Nueva cuenta</SheetTitle>
        </SheetHeader>
        <form action={formAction} className="flex flex-col gap-4 p-4">
          <Field data-invalid={!!errors.name}>
            <FieldLabel htmlFor="name">Nombre</FieldLabel>
            <Input
              id="name"
              name="name"
              type="text"
              placeholder="Ej: Carnicería"
              aria-invalid={!!errors.name}
              required
            />
            {errors.name && (
              <FieldDescription className="text-destructive">{errors.name}</FieldDescription>
            )}
          </Field>

          <Field data-invalid={!!errors.nature}>
            <FieldLabel>Tipo</FieldLabel>
            <Select name="nature" value={nature} onValueChange={setNature}>
              <SelectTrigger className="w-full" aria-invalid={!!errors.nature}>
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {NATURE_OPTIONS.map((opt) => (
                  <SelectItem key={opt.value} value={String(opt.value)}>
                    {opt.label}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
            {errors.nature && (
              <FieldDescription className="text-destructive">{errors.nature}</FieldDescription>
            )}
          </Field>

          <Field data-invalid={!!errors.group}>
            <FieldLabel>Rubro</FieldLabel>
            <Select name="group" value={selectedGroup} onValueChange={setGroup}>
              <SelectTrigger className="w-full" aria-invalid={!!errors.group}>
                <SelectValue placeholder="Elegí un rubro" />
              </SelectTrigger>
              <SelectContent>
                {rubros.map((r) => (
                  <SelectItem key={r.id} value={r.id}>
                    {r.name}
                  </SelectItem>
                ))}
                <SelectItem value={NEW_RUBRO}>+ Nuevo rubro…</SelectItem>
              </SelectContent>
            </Select>
            {errors.group && (
              <FieldDescription className="text-destructive">{errors.group}</FieldDescription>
            )}
          </Field>

          {selectedGroup === NEW_RUBRO && (
            <Field data-invalid={!!errors.newGroupName}>
              <FieldLabel htmlFor="newGroupName">Nombre del rubro</FieldLabel>
              <Input
                id="newGroupName"
                name="newGroupName"
                type="text"
                placeholder="Ej: Alimentos"
                aria-invalid={!!errors.newGroupName}
                required
              />
              {errors.newGroupName && (
                <FieldDescription className="text-destructive">{errors.newGroupName}</FieldDescription>
              )}
            </Field>
          )}

          {state.status === "error" && state.message && (
            <p className="text-sm text-destructive">{state.message}</p>
          )}

          <Separator />

          <Button type="submit" disabled={pending}>
            {pending ? "Creando..." : "Crear cuenta"}
          </Button>
        </form>
      </SheetContent>
    </Sheet>
  );
}
