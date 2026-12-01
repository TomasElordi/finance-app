import { GroupColor } from "../types/investment";

export type DisplayCurrency = "USD" | "ARS";

export function formatMoney(amount: number, currency: DisplayCurrency): string {
  return new Intl.NumberFormat("es-AR", {
    style: "currency",
    currency,
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  }).format(amount);
}

export function formatPercent(value: number): string {
  return `${new Intl.NumberFormat("es-AR", {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  }).format(value)}%`;
}

export function formatQuantity(value: number): string {
  return new Intl.NumberFormat("es-AR", { maximumFractionDigits: 4 }).format(value);
}

export function gainClass(value: number): string {
  if (value > 0.005) return "text-green-600 dark:text-green-500";
  if (value < -0.005) return "text-destructive";
  return "";
}

// Full class names so Tailwind picks them up.
export const GROUP_COLORS: Record<GroupColor, { label: string; row: string; dot: string; chart: string }> = {
  amber: { label: "Amarillo", row: "bg-amber-50 dark:bg-amber-950/30", dot: "bg-amber-400", chart: "#f59e0b" },
  slate: { label: "Gris", row: "bg-slate-100 dark:bg-slate-800/40", dot: "bg-slate-400", chart: "#94a3b8" },
  green: { label: "Verde", row: "bg-green-50 dark:bg-green-950/30", dot: "bg-green-500", chart: "#22c55e" },
  red: { label: "Rojo", row: "bg-red-50 dark:bg-red-950/30", dot: "bg-red-400", chart: "#f87171" },
  blue: { label: "Azul", row: "bg-blue-50 dark:bg-blue-950/30", dot: "bg-blue-500", chart: "#3b82f6" },
  purple: { label: "Violeta", row: "bg-purple-50 dark:bg-purple-950/30", dot: "bg-purple-500", chart: "#a855f7" },
  teal: { label: "Turquesa", row: "bg-teal-50 dark:bg-teal-950/30", dot: "bg-teal-500", chart: "#14b8a6" },
  pink: { label: "Rosa", row: "bg-pink-50 dark:bg-pink-950/30", dot: "bg-pink-400", chart: "#f472b6" },
};

// Target percents are usually typed with two decimals (1.87 + 1.88...), so a sum like
// 100.01 is rounding noise, not a misconfiguration.
export function targetIsOff(targetPercent: number): boolean {
  return Math.abs(targetPercent - 100) > 0.05;
}

// Argentina has no DST: UTC-3 gives its calendar day, matching the API.
export function todayInArgentina(): string {
  return new Date(Date.now() - 3 * 60 * 60 * 1000).toISOString().slice(0, 10);
}

export function formatDate(date: string): string {
  const [y, m, d] = date.split("-");
  return `${d}/${m}/${y}`;
}

// "28/11" for a UTC timestamp, on Argentina's calendar day.
export function formatShortDate(iso: string): string {
  const day = new Date(new Date(iso).getTime() - 3 * 60 * 60 * 1000).toISOString().slice(0, 10);
  return formatDate(day).slice(0, 5);
}

// Signed percent for price moves: "+2,34%" / "−1,05%".
export function formatChange(value: number): string {
  const sign = value > 0.005 ? "+" : value < -0.005 ? "−" : "";
  return `${sign}${formatPercent(Math.abs(value))}`;
}
