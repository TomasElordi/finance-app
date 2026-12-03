import { argentinaToday } from "./argentina-date";

// Year/month from the URL. The API rejects anything outside these bounds (Period.Validate),
// so an edited URL like ?month=13 falls back to the current period instead of loading an
// error page. Only plain integers count: parseInt would read "12abc" as 12.
export const MIN_YEAR = 2000;
export const MAX_YEAR = 2100;

function parseIntInRange(value: string | undefined, min: number, max: number): number | null {
  if (value === undefined || !/^\d{1,4}$/.test(value)) return null;
  const n = Number(value);
  return n >= min && n <= max ? n : null;
}

// The fallback is the current period in Argentina, not the server's (UTC) one.
export function parseYear(value: string | undefined, now: Date = new Date()): number {
  return parseIntInRange(value, MIN_YEAR, MAX_YEAR) ?? argentinaToday(now).year;
}

export function parseMonth(value: string | undefined, now: Date = new Date()): number {
  return parseIntInRange(value, 1, 12) ?? argentinaToday(now).month;
}

export function parsePeriod(
  params: { year?: string; month?: string },
  now: Date = new Date(),
): { year: number; month: number } {
  return { year: parseYear(params.year, now), month: parseMonth(params.month, now) };
}
