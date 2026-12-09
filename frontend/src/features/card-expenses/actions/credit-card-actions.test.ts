import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({ serverFetch: vi.fn() }));
vi.mock("next/cache", () => ({ revalidateTag: vi.fn(), refresh: vi.fn() }));

import { refresh, revalidateTag } from "next/cache";
import { serverFetch } from "@/src/shared/lib/api";
import { deleteCreditCardAction, saveCreditCardAction } from "./credit-card-actions";

const fetchMock = vi.mocked(serverFetch);
const idle = { status: "idle" } as const;
const ID = "3f2b8c1e-9a4d-4e6f-8b7a-1c2d3e4f5a6b";
const PAY = "0b0e7c1a-3d4f-4a8e-9b1c-2d3e4f5a6b7c";

function form(values: Record<string, string>) {
  const data = new FormData();
  for (const [k, v] of Object.entries(values)) data.append(k, v);
  return data;
}

const card = { name: " Visa ", closingDay: "25", dueDay: "7", paymentAccountId: PAY, liabilityAccountId: "" };

beforeEach(() => {
  vi.resetAllMocks();
  fetchMock.mockResolvedValue({ success: true, message: "", data: {} });
});

describe("saveCreditCardAction", () => {
  it("creates a card and refreshes cards, the statement and the cash flow", async () => {
    expect(await saveCreditCardAction(idle, form(card))).toEqual({ status: "success" });
    expect(fetchMock).toHaveBeenCalledWith("/card/cards", {
      method: "POST",
      auth: true,
      body: JSON.stringify({ name: "Visa", closingDay: 25, dueDay: 7, paymentAccountId: PAY, liabilityAccountId: null }),
    });
    for (const tag of ["credit-cards", "card-items", "cashflow"]) expect(revalidateTag).toHaveBeenCalledWith(tag, {});
    expect(refresh).toHaveBeenCalled();
  });

  it("updates the card when the form has its id", async () => {
    await saveCreditCardAction(idle, form({ ...card, id: ID }));
    expect(fetchMock).toHaveBeenCalledWith(`/card/cards/${ID}`, expect.objectContaining({ method: "PUT" }));
  });

  it.each([
    ["empty name", { name: " " }],
    ["day 0", { closingDay: "0" }],
    ["day 32", { dueDay: "32" }],
    ["no payment account", { paymentAccountId: "" }],
  ])("rejects %s without calling the API", async (_, overrides) => {
    expect((await saveCreditCardAction(idle, form({ ...card, ...overrides }))).status).toBe("error");
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("returns the API message on failure", async () => {
    fetchMock.mockResolvedValue({ success: false, message: "La cuenta de pago no existe.", data: null });
    expect(await saveCreditCardAction(idle, form(card))).toEqual({ status: "error", message: "La cuenta de pago no existe.", errors: {} });
  });
});

describe("deleteCreditCardAction", () => {
  it("deletes by id and rejects anything that isn't a UUID", async () => {
    await deleteCreditCardAction(ID);
    expect(fetchMock).toHaveBeenCalledWith(`/card/cards/${ID}`, { method: "DELETE", auth: true });
    expect((await deleteCreditCardAction("1?x=y")).status).toBe("error");
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });
});
