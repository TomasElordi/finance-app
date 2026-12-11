import { CashflowDay, CashflowMovement, CashflowMovementKind, CashflowPeriod, CashflowStatus } from "../types/cashflow";

const MONTHS = ["ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sep", "oct", "nov", "dic"];

// "2026-12-09" -> "9 dic". Dates are calendar days: no time zone involved.
export function formatDay(date: string): string {
  const [, month, day] = date.split("-").map(Number);
  return `${day} ${MONTHS[month - 1]}`;
}

// Whether year/month is before, the same as or after the month of `today` (yyyy-mm-dd).
export function periodOf({ today }: { today: string }, year: number, month: number): CashflowPeriod {
  const [todayYear, todayMonth] = today.split("-").map(Number);
  const diff = year * 12 + month - (todayYear * 12 + todayMonth);
  return diff < 0 ? "past" : diff === 0 ? "current" : "next";
}

export interface ChartPoint {
  date: string;
  label: string;
  // Closing balance of a real day (up to today), else null.
  real: number | null;
  // Closing balance of a projected day. Today has both, so the two lines meet.
  projected: number | null;
}

export function chartPoints(days: CashflowDay[], today: string): ChartPoint[] {
  return days.map((d) => ({
    date: d.date,
    label: formatDay(d.date),
    real: d.date <= today ? d.closing : null,
    projected: d.date >= today ? d.closing : null,
  }));
}

export const MOVEMENT_KIND_LABELS: Record<CashflowMovementKind, string> = {
  Entry: "Asiento",
  Card: "Tarjeta",
  FixedBudget: "Presupuesto",
  VariableBudget: "Gasto variable",
  Event: "Evento",
};

export interface UpcomingRow {
  date: string;
  movement: CashflowMovement;
}

// The concrete movements still to come, in date order: due cards, budgets with a day, events
// and entries already loaded with a future date. The daily variable spending goes apart.
export function upcomingRows(days: CashflowDay[]): UpcomingRow[] {
  return days
    .filter((d) => d.projected)
    .flatMap((d) => d.movements.filter((m) => m.kind !== "VariableBudget").map((movement) => ({ date: d.date, movement })));
}

// Total variable spending projected per month ("2026-12" -> amount, negative).
export function variableByMonth(days: CashflowDay[]): { month: string; total: number; days: number }[] {
  const totals = new Map<string, { total: number; days: number }>();
  for (const d of days) {
    for (const m of d.movements) {
      if (m.kind !== "VariableBudget") continue;
      const key = d.date.slice(0, 7);
      const current = totals.get(key) ?? { total: 0, days: 0 };
      totals.set(key, { total: round2(current.total + m.amount), days: current.days + 1 });
    }
  }
  return [...totals.entries()].map(([month, v]) => ({ month, ...v }));
}

function round2(value: number): number {
  return Math.round(value * 100) / 100;
}

export const STATUS_STYLES: Record<CashflowStatus, { label: string; className: string }> = {
  Ok: { label: "Holgado", className: "text-emerald-600 dark:text-emerald-400" },
  Warning: { label: "Debajo del colchón", className: "text-amber-600 dark:text-amber-400" },
  Danger: { label: "En descubierto", className: "text-destructive" },
};

const MONTH_NAMES = [
  "enero", "febrero", "marzo", "abril", "mayo", "junio",
  "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre",
];

// "2027-01" -> "enero 2027"
export function formatMonth(key: string): string {
  const [year, month] = key.split("-").map(Number);
  return `${MONTH_NAMES[month - 1]} ${year}`;
}

export type BalanceZone = "ok" | "belowCushion" | "negative";

// Hard color stops for a vertical gradient over a chart series, so the part below the cushion
// and the part below zero get their own color. Offsets are relative to the shape's bounding
// box: from the series' highest value (0) to its lowest, or to zero when `toZero` (an area
// filled down to the axis). Null when the shape has no height (a flat line can't take a gradient).
export function balanceZoneStops(
  values: (number | null)[],
  cushion: number | null,
  toZero: boolean,
): { offset: number; zone: BalanceZone }[] | null {
  const nums = values.filter((v): v is number => v !== null);
  if (nums.length === 0) return null;
  const top = Math.max(...nums);
  const bottom = toZero ? Math.min(...nums, 0) : Math.min(...nums);
  if (top === bottom) return null;
  const at = (v: number) => Math.min(1, Math.max(0, (top - v) / (top - bottom)));

  const stops: { offset: number; zone: BalanceZone }[] = [{ offset: 0, zone: "ok" }];
  const thresholds: [number, BalanceZone][] = [];
  if (cushion !== null && cushion > 0) thresholds.push([cushion, "belowCushion"]);
  thresholds.push([0, "negative"]);
  for (const [value, zone] of thresholds) {
    // Never reached: no part of the shape goes below it.
    if (value <= bottom) continue;
    const offset = at(value);
    const prev = stops[stops.length - 1];
    // Same offset twice makes a hard edge between the two colors.
    stops.push({ offset, zone: prev.zone }, { offset, zone });
  }
  stops.push({ offset: 1, zone: stops[stops.length - 1].zone });
  return stops;
}
