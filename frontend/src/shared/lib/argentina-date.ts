// "Today" is the calendar day in Argentina, like the API (ArgentinaTime): the server runs in
// UTC, where from 21:00 on a month's last day it's already the next month. Argentina has no
// DST, so a fixed UTC-3 offset gives its calendar day without relying on the host's time zone.
const ARGENTINA_OFFSET_MS = -3 * 60 * 60 * 1000;

export interface CalendarDay {
  year: number;
  month: number;
  day: number;
}

function shifted(now: Date): Date {
  return new Date(now.getTime() + ARGENTINA_OFFSET_MS);
}

export function argentinaToday(now: Date = new Date()): CalendarDay {
  const d = shifted(now);
  return { year: d.getUTCFullYear(), month: d.getUTCMonth() + 1, day: d.getUTCDate() };
}

// Today in Argentina as YYYY-MM-DD.
export function argentinaTodayIso(now: Date = new Date()): string {
  return shifted(now).toISOString().slice(0, 10);
}
