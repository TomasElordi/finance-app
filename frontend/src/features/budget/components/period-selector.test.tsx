// @vitest-environment jsdom
import { afterEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen } from "@testing-library/react";

const push = vi.fn();
vi.mock("next/navigation", () => ({
  useRouter: () => ({ push }),
  useSearchParams: () => new URLSearchParams("vista=cuenta"),
}));

import { argentinaToday } from "@/src/shared/lib/argentina-date";
import PeriodSelector from "./period-selector";

afterEach(() => {
  cleanup();
  vi.resetAllMocks();
});

const buttons = () => screen.getAllByRole("button");
const next = () => buttons()[1];

describe("PeriodSelector", () => {
  const today = argentinaToday();

  it("stops at the current month by default", () => {
    render(<PeriodSelector year={today.year} month={today.month} />);
    expect((next() as HTMLButtonElement).disabled).toBe(true);
  });

  it("stops at maxMonthsAhead past the current month", () => {
    const nextMonth = new Date(today.year, today.month, 1);
    render(<PeriodSelector year={today.year} month={today.month} maxMonthsAhead={1} />);
    expect((next() as HTMLButtonElement).disabled).toBe(false);
    cleanup();

    render(<PeriodSelector year={nextMonth.getFullYear()} month={nextMonth.getMonth() + 1} maxMonthsAhead={1} />);
    expect((next() as HTMLButtonElement).disabled).toBe(true);
  });

  it("goes past the current month with allowFuture, keeping other params", () => {
    render(<PeriodSelector year={today.year} month={today.month} allowFuture />);
    expect((next() as HTMLButtonElement).disabled).toBe(false);

    fireEvent.click(next());

    const expected = new Date(today.year, today.month, 1);
    const params = new URLSearchParams(push.mock.calls[0][0].slice(1));
    expect(params.get("year")).toBe(String(expected.getFullYear()));
    expect(params.get("month")).toBe(String(expected.getMonth() + 1));
    expect(params.get("vista")).toBe("cuenta");
  });

  it("keeps going from a future month", () => {
    render(<PeriodSelector year={2100} month={11} allowFuture />);
    fireEvent.click(next());
    expect(push).toHaveBeenCalledWith("?vista=cuenta&year=2100&month=12");
  });
});
