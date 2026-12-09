"use client";

import { Area, AreaChart, CartesianGrid, ReferenceLine, XAxis, YAxis } from "recharts";
import { ChartContainer, ChartTooltip } from "@/src/shared/components/ui/chart";
import { formatCurrency } from "@/src/features/accounts/utils/format";
import { cn } from "@/src/shared/lib/utils";
import { CashflowDay } from "../types/cashflow";
import { BalanceZone, balanceZoneStops, chartPoints, formatDay, MOVEMENT_KIND_LABELS } from "../utils/cashflow";

const chartConfig = {
  real: { label: "Real", color: "var(--chart-1)" },
  projected: { label: "Proyectado", color: "var(--chart-2)" },
};

const ZONE_COLORS: Record<Exclude<BalanceZone, "ok">, string> = {
  belowCushion: "#f59e0b",
  negative: "var(--destructive)",
};

// A vertical gradient for a series' line: its own color above the cushion, amber below it
// and red below zero (the fill stays plain: it always reaches down to zero). Without height it's just the series' color.
function zoneFill(id: string, base: string, stops: ReturnType<typeof balanceZoneStops>) {
  if (!stops) return { ref: base, def: null };
  return {
    ref: `url(#${id})`,
    def: (
      <linearGradient id={id} x1="0" y1="0" x2="0" y2="1" key={id}>
        {stops.map((s, i) => (
          <stop key={i} offset={s.offset} stopColor={s.zone === "ok" ? base : ZONE_COLORS[s.zone]} />
        ))}
      </linearGradient>
    ),
  };
}

interface CashflowChartProps {
  days: CashflowDay[];
  today: string;
  cushion: number | null;
}

export default function CashflowChart({ days, today, cushion }: CashflowChartProps) {
  const data = chartPoints(days, today);
  const byDate = new Map(days.map((d) => [d.date, d]));
  const real = data.map((p) => p.real);
  const projected = data.map((p) => p.projected);
  const realLine = zoneFill("cashflow-real-line", "var(--color-real)", balanceZoneStops(real, cushion, false));
  const projLine = zoneFill("cashflow-proj-line", "var(--color-projected)", balanceZoneStops(projected, cushion, false));

  return (
    <ChartContainer config={chartConfig} className="h-[320px] w-full">
      <AreaChart data={data} margin={{ top: 8, right: 8, bottom: 8, left: 8 }}>
        <defs>{[realLine.def, projLine.def]}</defs>
        <CartesianGrid vertical={false} />
        <XAxis dataKey="label" tickLine={false} axisLine={false} tickMargin={8} fontSize={11} minTickGap={16} />
        <YAxis tickLine={false} axisLine={false} tickFormatter={(v) => formatCurrency(v)} fontSize={11} width={100} />
        <ReferenceLine y={0} stroke="var(--destructive)" strokeOpacity={0.6} />
        {cushion !== null && cushion > 0 && (
          <ReferenceLine
            y={cushion}
            stroke="var(--chart-4)"
            strokeDasharray="2 4"
            label={{ value: "Colchón", position: "insideTopLeft", fontSize: 11, fill: "var(--muted-foreground)" }}
          />
        )}
        <ChartTooltip
          content={({ active, payload }) => {
            const date = payload?.[0]?.payload?.date as string | undefined;
            const day = date ? byDate.get(date) : undefined;
            if (!active || !day) return null;
            return <DayTooltip day={day} />;
          }}
        />
        <Area
          dataKey="real"
          type="monotone"
          stroke={realLine.ref}
          fill="var(--color-real)"
          fillOpacity={0.15}
          strokeWidth={2}
          connectNulls={false}
          isAnimationActive={false}
        />
        <Area
          dataKey="projected"
          type="monotone"
          stroke={projLine.ref}
          fill="var(--color-projected)"
          fillOpacity={0.08}
          strokeWidth={2}
          strokeDasharray="6 4"
          connectNulls={false}
          isAnimationActive={false}
        />
      </AreaChart>
    </ChartContainer>
  );
}

function DayTooltip({ day }: { day: CashflowDay }) {
  return (
    <div className="grid min-w-56 max-w-80 gap-1.5 rounded-lg border bg-background px-3 py-2 text-xs shadow-xl">
      <div className="flex items-center justify-between gap-4 font-medium">
        <span>{formatDay(day.date)}</span>
        <span className="text-muted-foreground">{day.projected ? "Proyectado" : "Real"}</span>
      </div>
      <Row label="Saldo inicial" amount={day.opening} muted />
      {day.movements.map((m, i) => (
        <Row
          key={i}
          label={`${m.kind === "VariableBudget" ? m.title : `${MOVEMENT_KIND_LABELS[m.kind]}: ${m.title}`}${m.overdue ? " (atrasado)" : ""}${m.assumed ? " (supuesto)" : ""}`}
          amount={m.amount}
        />
      ))}
      <div className="border-t pt-1">
        <Row label="Saldo final" amount={day.closing} bold />
      </div>
    </div>
  );
}

function Row({ label, amount, muted, bold }: { label: string; amount: number; muted?: boolean; bold?: boolean }) {
  return (
    <div className={cn("flex items-center justify-between gap-4", muted && "text-muted-foreground", bold && "font-semibold")}>
      <span className="truncate">{label}</span>
      <span className="tabular-nums">{formatCurrency(amount)}</span>
    </div>
  );
}
