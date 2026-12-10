// @vitest-environment jsdom
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";

vi.mock("../actions/upsert-budgets", () => ({ upsertBudgetsAction: vi.fn() }));
vi.mock("../actions/delete-budget", () => ({ deleteBudgetAction: vi.fn() }));
vi.mock("@/src/features/cashflow/actions/settings-actions", () => ({ setExpectedDayAction: vi.fn() }));

import { upsertBudgetsAction } from "../actions/upsert-budgets";
import { setExpectedDayAction } from "@/src/features/cashflow/actions/settings-actions";
import { Account, AccountGroup } from "@/src/features/accounts/types/account";
import BudgetSheet from "./budget-sheet";

const upsertMock = vi.mocked(upsertBudgetsAction);
const dayMock = vi.mocked(setExpectedDayAction);

const rubro = { id: "g1", name: "Servicios", nature: "Expense", balance: 0, accountCount: 2, archived: false, isCash: false } as AccountGroup;
const account = (id: string, name: string, expectedDay: number | null) =>
  ({ id, name, nature: "Expense", balance: 0, groupId: "g1", groupName: "Servicios", archived: false, expectedDay }) as Account;
const accounts = [account("a1", "Luz", 10), account("a2", "Gas", null)];

beforeEach(() => {
  upsertMock.mockResolvedValue({ status: "success" });
  dayMock.mockResolvedValue({ status: "success" });
});

afterEach(() => {
  cleanup();
  vi.resetAllMocks();
});

function open() {
  render(<BudgetSheet groups={[rubro]} accounts={accounts} budgets={[]} year={2026} month={12} hasExistingBudgets={false} />);
  fireEvent.click(screen.getByRole("button", { name: /definir presupuesto/i }));
}

const day = (name: string) => screen.getByLabelText(`Día de pago de ${name}`) as HTMLInputElement;
const save = () => fireEvent.click(screen.getByRole("button", { name: "Guardar" }));

describe("BudgetSheet payment days", () => {
  it("shows each account's day", () => {
    open();
    expect(day("Luz").value).toBe("10");
    expect(day("Gas").value).toBe("");
  });

  it("saves only the days that changed", async () => {
    open();
    fireEvent.change(day("Gas"), { target: { value: "15" } });
    save();
    await waitFor(() => expect(dayMock).toHaveBeenCalledTimes(1));
    expect(dayMock).toHaveBeenCalledWith("a2", "15");
    expect(upsertMock).not.toHaveBeenCalled();
  });

  it("clears a day", async () => {
    open();
    fireEvent.change(day("Luz"), { target: { value: "" } });
    save();
    await waitFor(() => expect(dayMock).toHaveBeenCalledWith("a1", ""));
  });

  it("saves amounts and days together", async () => {
    open();
    fireEvent.change(screen.getByLabelText("Luz"), { target: { value: "5000" } });
    fireEvent.change(day("Luz"), { target: { value: "12" } });
    save();
    await waitFor(() => expect(dayMock).toHaveBeenCalledWith("a1", "12"));
    expect(upsertMock).toHaveBeenCalledWith([{ accountId: "a1", year: 2026, month: 12, amount: 5000 }]);
  });

  it("shows the error of a day and keeps the sheet open", async () => {
    dayMock.mockResolvedValue({ status: "error", message: "El día tiene que estar entre 1 y 31", errors: {} });
    open();
    fireEvent.change(day("Gas"), { target: { value: "40" } });
    save();
    expect(await screen.findByText("Gas: El día tiene que estar entre 1 y 31")).toBeTruthy();
    // The error can show while the save is still pending ("Guardando..."): wait for it to end.
    expect(await screen.findByRole("button", { name: "Guardar" })).toBeTruthy();
  });

  it("sends nothing when nothing changed", async () => {
    open();
    save();
    await new Promise((r) => setTimeout(r, 0));
    expect(dayMock).not.toHaveBeenCalled();
    expect(upsertMock).not.toHaveBeenCalled();
  });
});
