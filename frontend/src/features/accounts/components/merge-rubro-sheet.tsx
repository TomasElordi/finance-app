"use client";

import { useState } from "react";
import { Merge } from "lucide-react";
import { mergeRubroAction } from "@/src/features/accounts/actions/rubro-actions";
import { RubroWithAccounts } from "../utils/group-accounts";
import { useSheetAction } from "./use-sheet-action";
import { Sheet, SheetContent, SheetHeader, SheetTitle, SheetTrigger } from "@/src/shared/components/ui/sheet";
import { Button } from "@/src/shared/components/ui/button";
import { Field, FieldDescription, FieldLabel } from "@/src/shared/components/ui/field";
import { Separator } from "@/src/shared/components/ui/separator";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/src/shared/components/ui/select";

interface MergeRubroSheetProps {
  rubro: RubroWithAccounts;
  // Rubros of the same nature it can be merged into
  targets: RubroWithAccounts[];
}

export default function MergeRubroSheet({ rubro, targets }: MergeRubroSheetProps) {
  const { open, setOpen, formAction, pending, error } = useSheetAction(mergeRubroAction);
  const [target, setTarget] = useState("");

  if (targets.length === 0) return null;

  return (
    <Sheet open={open} onOpenChange={setOpen}>
      <SheetTrigger asChild>
        <Button variant="ghost" size="icon-sm" aria-label={`Fusionar el rubro ${rubro.name} en otro`}>
          <Merge className="h-4 w-4" />
        </Button>
      </SheetTrigger>
      <SheetContent>
        <SheetHeader>
          <SheetTitle>Fusionar {rubro.name}</SheetTitle>
        </SheetHeader>
        <form action={formAction} className="flex flex-col gap-4 p-4">
          <input type="hidden" name="id" value={rubro.id} />
          <p className="text-sm text-muted-foreground">
            Sus cuentas pasan al rubro que elijas, sus presupuestos se suman a los de ese rubro mes por mes,
            y {rubro.name} se elimina. Los asientos y saldos no cambian.
          </p>
          <Field>
            <FieldLabel>Fusionar en</FieldLabel>
            <Select name="targetGroupId" value={target} onValueChange={setTarget}>
              <SelectTrigger className="w-full">
                <SelectValue placeholder="Elegí un rubro" />
              </SelectTrigger>
              <SelectContent>
                {targets.map((t) => (
                  <SelectItem key={t.id} value={t.id}>
                    {t.name}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </Field>
          {error && <FieldDescription className="text-destructive">{error}</FieldDescription>}
          <Separator />
          <Button type="submit" disabled={pending || !target}>
            {pending ? "Fusionando..." : "Fusionar"}
          </Button>
        </form>
      </SheetContent>
    </Sheet>
  );
}
