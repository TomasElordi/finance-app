"use client";

import { createRubroAction } from "@/src/features/accounts/actions/rubro-actions";
import { NatureType } from "@/src/features/accounts/types/account";
import { NATURE_OPTIONS } from "../utils/nature";
import { useSheetAction } from "./use-sheet-action";
import { Sheet, SheetContent, SheetHeader, SheetTitle, SheetTrigger } from "@/src/shared/components/ui/sheet";
import { Button } from "@/src/shared/components/ui/button";
import { Input } from "@/src/shared/components/ui/input";
import { Field, FieldDescription, FieldLabel } from "@/src/shared/components/ui/field";
import { Separator } from "@/src/shared/components/ui/separator";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/src/shared/components/ui/select";

export default function CreateRubroSheet() {
  const { open, setOpen, formAction, pending, error } = useSheetAction(createRubroAction);

  return (
    <Sheet open={open} onOpenChange={setOpen}>
      <SheetTrigger asChild>
        <Button variant="outline">Nuevo rubro</Button>
      </SheetTrigger>
      <SheetContent>
        <SheetHeader>
          <SheetTitle>Nuevo rubro</SheetTitle>
        </SheetHeader>
        <form action={formAction} className="flex flex-col gap-4 p-4">
          <p className="text-sm text-muted-foreground">
            Un rubro agrupa cuentas del mismo tipo (por ejemplo Alimentos agrupa Carnicería y Verdulería).
            Los presupuestos y los reportes se ven por rubro.
          </p>
          <Field>
            <FieldLabel htmlFor="rubro-name">Nombre</FieldLabel>
            <Input id="rubro-name" name="name" type="text" placeholder="Ej: Alimentos" required />
          </Field>
          <Field>
            <FieldLabel>Tipo</FieldLabel>
            <Select name="nature" defaultValue={String(NatureType.Expense)}>
              <SelectTrigger className="w-full">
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
          </Field>
          {error && <FieldDescription className="text-destructive">{error}</FieldDescription>}
          <Separator />
          <Button type="submit" disabled={pending}>
            {pending ? "Creando..." : "Crear rubro"}
          </Button>
        </form>
      </SheetContent>
    </Sheet>
  );
}
