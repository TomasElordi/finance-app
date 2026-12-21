"use client";

import { useRouter } from "next/navigation";
import { Cell, Label, Pie, PieChart } from "recharts";
import {
  ChartContainer,
  ChartTooltip,
  ChartTooltipContent,
} from "@/src/shared/components/ui/chart";
import { formatCurrency } from "@/src/features/accounts/utils/format";
import { compactCurrency } from "../utils/compact-currency";
import { ExpensesView, expensesHref } from "../utils/expenses-filter";
import { ExpensePie, formatShare } from "../utils/pie-slices";

interface ExpensePieChartProps {
  pie: ExpensePie;
  total: number;
  year: number;
  month: number;
  view: ExpensesView;
  selectedId?: string;
}

// The list below is its legend, and offers the same selection by keyboard and screen reader.
export default function ExpensePieChart({
  pie,
  total,
  year,
  month,
  view,
  selectedId,
}: ExpensePieChartProps) {
  const router = useRouter();
  const { slices, colors, hasNegatives } = pie;
  if (slices.length === 0) return null;

  // Matching by color also highlights "Otros" when the selected item is inside it
  const selectedColor = selectedId ? colors[selectedId] : undefined;

  return (
    <div className="flex flex-col gap-2">
      <div aria-hidden="true">
        <ChartContainer config={{}} className="h-[220px] w-full">
          <PieChart accessibilityLayer={false}>
            <ChartTooltip
              content={
                <ChartTooltipContent
                  hideLabel
                  formatter={(value, name) => (
                    <div className="flex flex-col gap-0.5">
                      <span className="text-muted-foreground">{name}</span>
                      <span className="font-medium tabular-nums">
                        {formatCurrency(Number(value))} · {formatShare(Number(value), total)}
                      </span>
                    </div>
                  )}
                />
              }
            />
            <Pie
              data={slices}
              dataKey="amount"
              nameKey="name"
              innerRadius={64}
              outerRadius={100}
              startAngle={90}
              endAngle={-270}
              stroke="var(--background)"
              strokeWidth={slices.length > 1 ? 2 : 0}
              rootTabIndex={-1}
              isAnimationActive={false}
              onClick={(_, index) => {
                const id = slices[index]?.id;
                if (!id) return;
                router.push(
                  expensesHref(year, month, { view, id: id === selectedId ? undefined : id }),
                  { scroll: false },
                );
              }}
            >
              {slices.map((slice) => (
                <Cell
                  key={slice.id ?? "otros"}
                  fill={slice.color}
                  fillOpacity={selectedColor && slice.color !== selectedColor ? 0.35 : 1}
                  className={slice.id ? "cursor-pointer" : undefined}
                />
              ))}
              {/* Inside the chart, which only renders in the browser: Node and the browser can
                  format compact amounts differently, and that would break hydration */}
              <Label value="Total" position="center" dy={-12} className="fill-muted-foreground text-xs" />
              <Label
                value={compactCurrency.format(total)}
                position="center"
                dy={8}
                className="fill-foreground text-lg font-semibold"
              />
            </Pie>
          </PieChart>
        </ChartContainer>
      </div>
      {hasNegatives && (
        <p className="text-xs text-muted-foreground">
          Los montos negativos no aparecen en el gráfico, así que las porciones suman más que el
          total.
        </p>
      )}
    </div>
  );
}
