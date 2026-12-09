// @vitest-environment jsdom
import { afterEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen } from "@testing-library/react";

vi.mock("../actions/register-card-payment", () => ({ registerCardPaymentAction: vi.fn() }));

import { Account } from "@/src/features/accounts/types/account";
import { CardStatementPayment } from "../types/card-payment";
import CardPayments from "./card-payments";

afterEach(() => cleanup());

const account = (id: string, name: string, nature: string) =>
  ({ id, name, nature, balance: 0, groupId: nature, groupName: nature, archived: false, expectedDay: null }) as Account;
const accounts = [
  account("mp", "Mercado Pago", "Asset"),
  account("visa", "Visa", "Liability"),
  account("super", "Supermercado", "Expense"),
];

const statement: CardStatementPayment = {
  cardId: "c1",
  cardName: "Visa",
  year: 2026,
  month: 12,
  dueDate: "2026-12-20",
  total: 560,
  paymentAccountId: "mp",
  paymentAccountName: "Mercado Pago",
  liabilityAccountId: "visa",
  paid: false,
  paidByLiability: false,
  entryId: null,
  lines: [{ accountId: "super", accountName: "Supermercado", amount: 480 }],
  unassigned: 80,
};

describe("CardPayments", () => {
  it("offers to register a pending payment and previews the entry", () => {
    render(<CardPayments payments={[statement]} accounts={accounts} />);
    expect(screen.getByText("Pendiente")).toBeTruthy();
    fireEvent.click(screen.getByRole("button", { name: /registrar pago/i }));
    expect(screen.getAllByText("Supermercado").length).toBeGreaterThan(0);
    expect((screen.getByLabelText("Fecha del pago") as HTMLInputElement).value).toBe("2026-12-20");
    expect(screen.getByText(/ítems sin cuenta o de otras personas/i)).toBeTruthy();
  });

  it("asks for no account when every item has one", () => {
    render(<CardPayments payments={[{ ...statement, unassigned: 0 }]} accounts={accounts} />);
    fireEvent.click(screen.getByRole("button", { name: /registrar pago/i }));
    expect(screen.queryByText(/ítems sin cuenta o de otras personas/i)).toBeNull();
  });

  it("shows a registered payment without the button", () => {
    render(<CardPayments payments={[{ ...statement, paid: true, entryId: "e1" }]} accounts={accounts} />);
    expect(screen.getByText(/pago registrado/i)).toBeTruthy();
    expect(screen.queryByRole("button", { name: /registrar pago/i })).toBeNull();
  });

  it("can still register a statement marked paid by hand", () => {
    render(<CardPayments payments={[{ ...statement, paid: true }]} accounts={accounts} />);
    expect(screen.getByText("Marcado como pagado, sin asiento")).toBeTruthy();
    expect(screen.getByRole("button", { name: /registrar pago/i })).toBeTruthy();
  });

  it("offers nothing when it was paid through the liability account", () => {
    render(<CardPayments payments={[{ ...statement, paid: true, paidByLiability: true }]} accounts={accounts} />);
    expect(screen.queryByRole("button", { name: /registrar pago/i })).toBeNull();
  });

  it("hides cards with nothing to pay", () => {
    const { container } = render(<CardPayments payments={[{ ...statement, total: 0, lines: [], unassigned: 0 }]} accounts={accounts} />);
    expect(container.innerHTML).toBe("");
  });
});
