import { describe, expect, it } from "vitest";
import { CashflowDay, CashflowMovement } from "../types/cashflow";
import { balanceZoneStops, chartPoints, formatDay, formatMonth, periodOf, upcomingRows, variableByMonth } from "./cashflow";

function movement(overrides: Partial<CashflowMovement> = {}): CashflowMovement {
  return { kind: "Entry", title: "x", amount: -1, eventId: null, overdue: false, assumed: false, ...overrides };
}

function day(date: string, closing: number, projected: boolean, movements: CashflowMovement[] = []): CashflowDay {
  return { date, projected, opening: 0, movements, closing };
}

describe("formatDay", () => {
  it("shows the day and the short month without time zone shifts", () => {
    expect(formatDay("2026-12-01")).toBe("1 dic");
    expect(formatDay("2027-01-31")).toBe("31 ene");
  });
});

describe("periodOf", () => {
  it("compares the month with today's, across a year change", () => {
    const flow = { today: "2026-12-11" };
    expect(periodOf(flow, 2026, 11)).toBe("past");
    expect(periodOf(flow, 2025, 12)).toBe("past");
    expect(periodOf(flow, 2026, 12)).toBe("current");
    expect(periodOf(flow, 2027, 1)).toBe("next");
  });
});

describe("formatMonth", () => {
  it("names the month and year", () => {
    expect(formatMonth("2027-01")).toBe("enero 2027");
  });
});

describe("chartPoints", () => {
  it("splits real and projected balances, with today in both so the lines meet", () => {
    const points = chartPoints(
      [day("2026-12-08", 10, false), day("2026-12-09", 20, false), day("2026-12-10", 30, true)],
      "2026-12-09",
    );

    expect(points).toEqual([
      { date: "2026-12-08", label: "8 dic", real: 10, projected: null },
      { date: "2026-12-09", label: "9 dic", real: 20, projected: 20 },
      { date: "2026-12-10", label: "10 dic", real: null, projected: 30 },
    ]);
  });

  it("shows a past month as real only", () => {
    const points = chartPoints([day("2026-11-29", 5, false), day("2026-11-30", 6, false)], "2026-12-09");
    expect(points.every((p) => p.projected === null)).toBe(true);
    expect(points.map((p) => p.real)).toEqual([5, 6]);
  });
});

describe("upcomingRows", () => {
  it("lists projected movements in order, without the daily variable spending", () => {
    const card = movement({ kind: "Card", title: "Vencimiento Visa", amount: -300 });
    const event = movement({ kind: "Event", title: "Aguinaldo", amount: 500 });
    const rows = upcomingRows([
      day("2026-12-09", 0, false, [movement({ title: "real" })]),
      day("2026-12-10", 0, true, [movement({ kind: "VariableBudget" }), card]),
      day("2026-12-18", 0, true, [event]),
    ]);

    expect(rows).toEqual([
      { date: "2026-12-10", movement: card },
      { date: "2026-12-18", movement: event },
    ]);
  });
});

describe("variableByMonth", () => {
  it("adds up the variable spending of each month without float drift", () => {
    const v = (amount: number) => movement({ kind: "VariableBudget", amount });
    const totals = variableByMonth([
      day("2026-12-30", 0, true, [v(-0.1)]),
      day("2026-12-31", 0, true, [v(-0.2)]),
      day("2027-01-01", 0, true, [v(-10)]),
    ]);

    expect(totals).toEqual([
      { month: "2026-12", total: -0.3, days: 2 },
      { month: "2027-01", total: -10, days: 1 },
    ]);
  });
});

describe("balanceZoneStops", () => {
  it("switches to the cushion color at the cushion and stays there when nothing goes below zero", () => {
    // Line from 1,000 down to 200: the cushion (600) is halfway.
    expect(balanceZoneStops([1000, null, 200], 600, false)).toEqual([
      { offset: 0, zone: "ok" },
      { offset: 0.5, zone: "ok" },
      { offset: 0.5, zone: "belowCushion" },
      { offset: 1, zone: "belowCushion" },
    ]);
  });

  it("measures an area down to zero and marks what goes below it", () => {
    const stops = balanceZoneStops([300, -100], 100, true)!;
    expect(stops.filter((s) => s.zone === "belowCushion")[0].offset).toBe(0.5);
    expect(stops.filter((s) => s.zone === "negative")[0].offset).toBe(0.75);
  });

  it("goes straight from ok to negative without a cushion", () => {
    const stops = balanceZoneStops([100, -100], null, false)!;
    expect(stops.map((s) => s.zone)).not.toContain("belowCushion");
    expect(stops.find((s) => s.zone === "negative")!.offset).toBe(0.5);
  });

  it("keeps a series entirely above the cushion in one color, down to its lowest point", () => {
    expect(balanceZoneStops([900, 800], 100, false)).toEqual([
      { offset: 0, zone: "ok" },
      { offset: 1, zone: "ok" },
    ]);
  });

  it("paints a series entirely below the cushion in the cushion color", () => {
    expect(balanceZoneStops([300, 200], 500, false)!.every((s) => s.offset === 0 || s.zone === "belowCushion")).toBe(true);
  });

  it("returns null for a flat or empty series", () => {
    expect(balanceZoneStops([500, 500], 100, false)).toBeNull();
    expect(balanceZoneStops([null, null], 100, true)).toBeNull();
  });
});
