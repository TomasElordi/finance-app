// @vitest-environment jsdom
import { afterEach, describe, expect, it, vi } from "vitest";
import { act, cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";

vi.mock("../actions/investment-actions", () => ({ fetchIolQuotesAction: vi.fn() }));

import { fetchIolQuotesAction } from "../actions/investment-actions";
import { InvestmentPortfolio, QuotesResult } from "../types/investment";
import IolQuotesSheet from "./iol-quotes-sheet";

const actionMock = vi.mocked(fetchIolQuotesAction);
const PASSWORD = "Pa$$w0rd-IOL";

const portfolio = {
  groups: [{ holdings: [{ autoPrice: true }, { autoPrice: false }, { autoPrice: true }] }],
} as unknown as InvestmentPortfolio;

const result = {
  updated: [],
  notFound: [],
  usdRate: 1200,
  portfolio: { groups: [], priceChangeUsd: null, priceChangePercent: null },
} as unknown as QuotesResult;

afterEach(() => {
  cleanup();
});

function open() {
  render(<IolQuotesSheet portfolio={portfolio} />);
  fireEvent.click(screen.getByRole("button", { name: /traer cotizaciones/i }));
}

const userInput = () => screen.getByLabelText("Usuario de IOL") as HTMLInputElement;
const passwordInput = () => screen.queryByLabelText("Contraseña") as HTMLInputElement | null;

function fill(user: string, password: string) {
  fireEvent.change(userInput(), { target: { value: user } });
  fireEvent.change(passwordInput()!, { target: { value: password } });
}

function submit() {
  fireEvent.submit(passwordInput()!.closest("form")!);
}

describe("IolQuotesSheet", () => {
  it("is disabled when no holding has automatic prices", () => {
    const none = { groups: [{ holdings: [{ autoPrice: false }] }] } as unknown as InvestmentPortfolio;
    render(<IolQuotesSheet portfolio={none} />);
    expect((screen.getByRole("button", { name: /traer cotizaciones/i }) as HTMLButtonElement).disabled).toBe(true);
  });

  it("leaves archived holdings out", () => {
    const archived = { groups: [{ holdings: [{ autoPrice: true, archived: true }] }] } as unknown as InvestmentPortfolio;
    render(<IolQuotesSheet portfolio={archived} />);
    expect((screen.getByRole("button", { name: /traer cotizaciones/i }) as HTMLButtonElement).disabled).toBe(true);
  });

  it("counts the holdings that will be updated", () => {
    open();
    expect(screen.getByText(/Actualiza el precio de 2 inversiones/)).toBeTruthy();
  });

  it("uses a password field with the autocomplete hints password managers expect", () => {
    open();
    expect(passwordInput()!.type).toBe("password");
    expect(passwordInput()!.autocomplete).toBe("current-password");
    expect(userInput().autocomplete).toBe("username");
  });

  it("asks for both fields without calling the action", () => {
    open();
    fill("  ", PASSWORD);
    submit();
    expect(screen.getByText("Ingresá tu usuario y contraseña de IOL.")).toBeTruthy();
    expect(actionMock).not.toHaveBeenCalled();
  });

  it("sends the trimmed username and the password as typed", async () => {
    actionMock.mockResolvedValue({ status: "success", result });
    open();
    fill("  ana  ", ` ${PASSWORD} `);
    submit();
    await waitFor(() => expect(actionMock).toHaveBeenCalledWith("ana", ` ${PASSWORD} `));
  });

  it("clears the password (but keeps the username) after a failed attempt", async () => {
    actionMock.mockResolvedValue({ status: "error", message: "Usuario o contraseña incorrectos" });
    open();
    fill("ana", PASSWORD);
    submit();

    await screen.findByText("Usuario o contraseña incorrectos");
    expect(passwordInput()!.value).toBe("");
    expect(userInput().value).toBe("ana");
  });

  it("replaces the form with the result after a successful fetch and drops the credentials", async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      actionMock.mockResolvedValue({ status: "success", result });
      open();
      fill("ana", PASSWORD);
      submit();

      await screen.findByText(/Se actualizaron 0 precios/);
      await act(async () => {
        vi.runAllTimers();
      });
      expect(passwordInput()).toBeNull();
      expect(document.body.innerHTML).not.toContain(PASSWORD);

      // Closing and opening again starts from an empty form.
      fireEvent.click(screen.getByRole("button", { name: "Cerrar" }));
      fireEvent.click(screen.getByRole("button", { name: /traer cotizaciones/i }));
      expect(userInput().value).toBe("");
      expect(passwordInput()!.value).toBe("");
    } finally {
      vi.useRealTimers();
    }
  });

  it("forgets typed credentials when the sheet is closed without submitting", () => {
    open();
    fill("ana", PASSWORD);
    fireEvent.click(screen.getByRole("button", { name: "Close" }));
    fireEvent.click(screen.getByRole("button", { name: /traer cotizaciones/i }));
    expect(userInput().value).toBe("");
    expect(passwordInput()!.value).toBe("");
    expect(actionMock).not.toHaveBeenCalled();
  });
});
