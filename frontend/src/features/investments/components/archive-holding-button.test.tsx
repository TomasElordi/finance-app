// @vitest-environment jsdom
import { afterEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";

vi.mock("../actions/investment-actions", () => ({ setHoldingArchivedAction: vi.fn() }));

import { setHoldingArchivedAction } from "../actions/investment-actions";
import { InvestmentHolding } from "../types/investment";
import ArchiveHoldingButton from "./archive-holding-button";

const actionMock = vi.mocked(setHoldingArchivedAction);
const holding = (quantity: number, archived = false) =>
  ({ id: "h1", ticker: "GGAL", quantity, archived }) as unknown as InvestmentHolding;

afterEach(() => {
  cleanup();
  actionMock.mockReset();
});

describe("ArchiveHoldingButton", () => {
  it("is disabled and says why while there are units", () => {
    render(<ArchiveHoldingButton holding={holding(3)} />);
    const button = screen.getByRole("button", { name: "Archivar GGAL" }) as HTMLButtonElement;
    expect(button.disabled).toBe(true);
    expect(button.parentElement!.title).toBe("Solo se puede archivar con cantidad 0");
  });

  it("archives a holding with quantity 0", async () => {
    actionMock.mockResolvedValue({ status: "success" });
    render(<ArchiveHoldingButton holding={holding(0)} />);
    fireEvent.click(screen.getByRole("button", { name: "Archivar GGAL" }));
    await waitFor(() => expect(actionMock).toHaveBeenCalledWith("h1", true));
  });

  it("unarchives an archived holding", async () => {
    actionMock.mockResolvedValue({ status: "success" });
    render(<ArchiveHoldingButton holding={holding(0, true)} />);
    fireEvent.click(screen.getByRole("button", { name: "Desarchivar GGAL" }));
    await waitFor(() => expect(actionMock).toHaveBeenCalledWith("h1", false));
  });

  it("shows the API's error", async () => {
    actionMock.mockResolvedValue({ status: "error", message: "GGAL still has units", errors: {} });
    render(<ArchiveHoldingButton holding={holding(0)} />);
    const button = screen.getByRole("button", { name: "Archivar GGAL" });
    fireEvent.click(button);
    await waitFor(() => expect(button.parentElement!.title).toBe("GGAL still has units"));
  });
});
