"use client";

import { ShieldCheck } from "lucide-react";
import { useSheetAction } from "@/src/features/accounts/components/use-sheet-action";
import { Sheet, SheetContent, SheetHeader, SheetTitle, SheetTrigger } from "@/src/shared/components/ui/sheet";
import { Button } from "@/src/shared/components/ui/button";
import { Input } from "@/src/shared/components/ui/input";
import { Field, FieldDescription, FieldLabel } from "@/src/shared/components/ui/field";
import { Separator } from "@/src/shared/components/ui/separator";
import { setCashCushionAction } from "../actions/settings-actions";

export default function CushionSheet({ cushion }: { cushion: number | null }) {
  const { open, setOpen, formAction, pending, error } = useSheetAction(setCashCushionAction);

  return (
    <Sheet open={open} onOpenChange={setOpen}>
      <SheetTrigger asChild>
        <Button variant="outline" size="sm">
          <ShieldCheck className="mr-2 h-4 w-4" />
          Colchón
        </Button>
      </SheetTrigger>
      <SheetContent>
        <SheetHeader>
          <SheetTitle>Colchón mínimo</SheetTitle>
        </SheetHeader>
        <form action={formAction} className="flex flex-col gap-4 p-4">
          <Field>
            <FieldLabel htmlFor="cash-cushion">Monto</FieldLabel>
            <Input id="cash-cushion" name="cashCushion" type="number" step="0.01" min="0" defaultValue={cushion ?? ""} placeholder="Ej: 100000" />
            <FieldDescription>
              El saldo que no querés perforar. El piso se marca en amarillo si queda por debajo, y en rojo si queda por
              debajo de cero. Dejalo vacío para no usar colchón.
            </FieldDescription>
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
