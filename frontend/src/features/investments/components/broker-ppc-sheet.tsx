"use client";

import { useState, useTransition } from "react";
import { Scale } from "lucide-react";
import {
  Sheet,
  SheetContent,
  SheetDescription,
  SheetHeader,
  SheetTitle,
  SheetTrigger,
} from "@/src/shared/components/ui/sheet";
import { Button } from "@/src/shared/components/ui/button";
import { Input } from "@/src/shared/components/ui/input";
import { Separator } from "@/src/shared/components/ui/separator";
import { InvestmentPortfolio } from "../types/investment";
import { GROUP_COLORS, formatMoney, formatQuantity } from "../utils/format";
import { brokerPpcItems } from "../utils/broker-ppc";
import { setBrokerPpcAction } from "../actions/investment-actions";

// Brings the PPC of the holdings to the one the broker shows, keeping the trades: the API
// rescales each holding's buys. Only the holdings with a PPC typed in change.
export default function BrokerPpcSheet({ portfolio }: { portfolio: InvestmentPortfolio }) {
  const holdings = portfolio.groups.flatMap((g) =>
    g.holdings.filter((h) => !h.archived && h.quantity > 0).map((h) => ({ ...h, color: g.color })),
  );
  const [open, setOpen] = useState(false);
  const [values, setValues] = useState<Record<string, string>>({});
  const [error, setError] = useState<string | null>(null);
  const [isPending, startTransition] = useTransition();

  function handleOpenChange(next: boolean) {
    if (next) {
      setValues({});
      setError(null);
    }
    setOpen(next);
  }

  function handleSave() {
    const parsed = brokerPpcItems(holdings, values);
    if ("error" in parsed) return setError(parsed.error);
    setError(null);
    startTransition(async () => {
      const result = await setBrokerPpcAction({ items: parsed.items });
      if (result.status === "error") return setError(result.message);
      setOpen(false);
    });
  }

  return (
    <Sheet open={open} onOpenChange={handleOpenChange}>
      <SheetTrigger asChild>
        <Button variant="outline" disabled={holdings.length === 0}>
          <Scale className="h-4 w-4" />
          Ajustar PPC
        </Button>
      </SheetTrigger>
      <SheetContent className="overflow-y-auto sm:max-w-md">
        <SheetHeader>
          <SheetTitle>Ajustar PPC al del broker</SheetTitle>
          <SheetDescription>
            Cargá el PPC en dólares que muestra tu broker. Se ajustan las compras de cada inversión para
            que el PPC quede igual; las ventas y las comisiones no cambian. La cantidad tiene que coincidir con la del broker.
            Dejá vacías las que no quieras cambiar.
          </SheetDescription>
        </SheetHeader>
        <div className="flex flex-col gap-4 p-4">
          <div className="flex flex-col gap-3">
            {holdings.map((h) => (
              <div key={h.id} className="flex items-center gap-3">
                <label htmlFor={`ppc-${h.id}`} className="flex min-w-0 flex-1 flex-col text-sm">
                  <span className="flex items-center gap-2 font-medium">
                    <span className={`size-2.5 rounded-full ${GROUP_COLORS[h.color].dot}`} />
                    {h.ticker}
                  </span>
                  <span className="text-xs text-muted-foreground">
                    {`Cant. ${formatQuantity(h.quantity)} · PPC ${formatMoney(h.averageCostUsd, "USD")}`}
                  </span>
                </label>
                <Input
                  id={`ppc-${h.id}`}
                  className="w-32"
                  type="text"
                  inputMode="decimal"
                  placeholder="PPC US$"
                  value={values[h.id] ?? ""}
                  onChange={(e) => setValues((v) => ({ ...v, [h.id]: e.target.value }))}
                />
              </div>
            ))}
          </div>
          {error && <p className="text-sm text-destructive">{error}</p>}
          <Separator />
          <Button onClick={handleSave} disabled={isPending}>
            {isPending ? "Guardando..." : "Ajustar PPC"}
          </Button>
        </div>
      </SheetContent>
    </Sheet>
  );
}
