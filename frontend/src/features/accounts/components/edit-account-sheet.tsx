"use client";

import { useState } from "react";
import { Pencil } from "lucide-react";
import { updateAccountAction } from "@/src/features/accounts/actions/rubro-actions";
import { Account } from "../types/account";
import { RubroWithAccounts } from "../utils/group-accounts";
import { useSheetAction } from "./use-sheet-action";
import { Sheet, SheetContent, SheetHeader, SheetTitle, SheetTrigger } from "@/src/shared/components/ui/sheet";
import { Button } from "@/src/shared/components/ui/button";
import { Input } from "@/src/shared/components/ui/input";
import { Field, FieldDescription, FieldLabel } from "@/src/shared/components/ui/field";
import { Separator } from "@/src/shared/components/ui/separator";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/src/shared/components/ui/select";

interface EditAccountSheetProps {
  account: Account;
  // Rubros of the account's nature
  rubros: RubroWithAccounts[];
}

export default function EditAccountSheet({ account, rubros }: EditAccountSheetProps) {
  const { open, setOpen, formAction, pending, error } = useSheetAction(updateAccountAction);
  const [groupId, setGroupId] = useState(account.groupId);

  return (
    <Sheet open={open} onOpenChange={setOpen}>
      <SheetTrigger asChild>
        <Button variant="ghost" size="icon-sm" aria-label={`Editar la cuenta ${account.name}`}>
          <Pencil className="h-4 w-4" />
        </Button>
      </SheetTrigger>
      <SheetContent>
        <SheetHeader>
          <SheetTitle>Editar cuenta</SheetTitle>
        </SheetHeader>
        <form action={formAction} className="flex flex-col gap-4 p-4">
          <input type="hidden" name="id" value={account.id} />
          <Field>
            <FieldLabel htmlFor={`account-${account.id}`}>Nombre</FieldLabel>
            <Input id={`account-${account.id}`} name="name" type="text" defaultValue={account.name} required />
          </Field>
          <Field>
            <FieldLabel>Rubro</FieldLabel>
            <Select name="groupId" value={groupId} onValueChange={setGroupId}>
              <SelectTrigger className="w-full">
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {rubros.map((r) => (
                  <SelectItem key={r.id} value={r.id}>
                    {r.name}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
            <FieldDescription>Los asientos y el saldo de la cuenta no cambian.</FieldDescription>
          </Field>
          {error && <FieldDescription className="text-destructive">{error}</FieldDescription>}
          <Separator />
          <Button type="submit" disabled={pending}>
            {pending ? "Guardando..." : "Guardar"}
          </Button>
        </form>
      </SheetContent>
    </Sheet>
  );
}
