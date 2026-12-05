"use client";

import { Pencil } from "lucide-react";
import { renameRubroAction } from "@/src/features/accounts/actions/rubro-actions";
import { RubroWithAccounts } from "../utils/group-accounts";
import { useSheetAction } from "./use-sheet-action";
import { Sheet, SheetContent, SheetHeader, SheetTitle, SheetTrigger } from "@/src/shared/components/ui/sheet";
import { Button } from "@/src/shared/components/ui/button";
import { Input } from "@/src/shared/components/ui/input";
import { Field, FieldDescription, FieldLabel } from "@/src/shared/components/ui/field";
import { Separator } from "@/src/shared/components/ui/separator";

export default function RenameRubroSheet({ rubro }: { rubro: RubroWithAccounts }) {
  const { open, setOpen, formAction, pending, error } = useSheetAction(renameRubroAction);

  return (
    <Sheet open={open} onOpenChange={setOpen}>
      <SheetTrigger asChild>
        <Button variant="ghost" size="icon-sm" aria-label={`Renombrar el rubro ${rubro.name}`}>
          <Pencil className="h-4 w-4" />
        </Button>
      </SheetTrigger>
      <SheetContent>
        <SheetHeader>
          <SheetTitle>Renombrar rubro</SheetTitle>
        </SheetHeader>
        <form action={formAction} className="flex flex-col gap-4 p-4">
          <input type="hidden" name="id" value={rubro.id} />
          <Field>
            <FieldLabel htmlFor={`rubro-${rubro.id}`}>Nombre</FieldLabel>
            <Input id={`rubro-${rubro.id}`} name="name" type="text" defaultValue={rubro.name} required />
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
