import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({ serverFetch: vi.fn() }));
vi.mock("next/cache", () => ({ revalidateTag: vi.fn(), refresh: vi.fn() }));

import { refresh, revalidateTag } from "next/cache";
import { serverFetch } from "@/src/shared/lib/api";
import { registerCardPaymentAction } from "./register-card-payment";

const fetchMock = vi.mocked(serverFetch);
const idle = { status: "idle" } as const;
const CARD = "3f2b8c1e-9a4d-4e6f-8b7a-1c2d3e4f5a6b";
const PAYMENT = "0b0e7c1a-3d4f-4a8e-9b1c-2d3e4f5a6b7c";
const LIABILITY = "7a1d2c3b-4e5f-4a6b-8c7d-9e0f1a2b3c4d";

function form(values: Record<string, string>) {
  const data = new FormData();
  for (const [k, v] of Object.entries(values)) data.append(k, v);
  return data;
}

const payment = { cardId: CARD, year: "2026", month: "12", date: "2026-12-20", paymentAccountId: PAYMENT, unassignedAccountId: LIABILITY };

beforeEach(() => {
  vi.resetAllMocks();
  fetchMock.mockResolvedValue({ success: true, message: "", data: {} });
});

describe("registerCardPaymentAction", () => {
  it("registers the payment and refreshes the views derived from entries", async () => {
    expect(await registerCardPaymentAction(idle, form(payment))).toEqual({ status: "success" });
    expect(fetchMock).toHaveBeenCalledWith(`/card/cards/${CARD}/statements/2026/12/payment`, {
      method: "POST",
      auth: true,
      body: JSON.stringify({ date: "2026-12-20", paymentAccountId: PAYMENT, unassignedAccountId: LIABILITY }),
    });
    for (const tag of ["cashflow", "entries", "accounts", "reports", "budget-summary"])
      expect(revalidateTag).toHaveBeenCalledWith(tag, {});
    expect(refresh).toHaveBeenCalled();
  });

  it("sends no account for unassigned items when none was picked", async () => {
    await registerCardPaymentAction(idle, form({ ...payment, unassignedAccountId: "" }));
    expect(fetchMock).toHaveBeenCalledWith(
      expect.any(String),
      expect.objectContaining({ body: JSON.stringify({ date: "2026-12-20", paymentAccountId: PAYMENT, unassignedAccountId: null }) }),
    );
  });

  it.each([
    ["cardId", "nope"],
    ["month", "13"],
    ["year", "1999"],
    ["date", ""],
    ["paymentAccountId", ""],
    ["unassignedAccountId", "nope"],
  ])("rejects an invalid %s without calling the API", async (field, value) => {
    const result = await registerCardPaymentAction(idle, form({ ...payment, [field]: value }));
    expect(result.status).toBe("error");
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("returns the API message on failure", async () => {
    fetchMock.mockResolvedValue({ success: false, message: "El pago de este resumen ya está registrado.", data: null });
    expect(await registerCardPaymentAction(idle, form(payment))).toEqual({
      status: "error",
      message: "El pago de este resumen ya está registrado.",
      errors: {},
    });
    expect(refresh).not.toHaveBeenCalled();
  });

  it("returns a connection error when the request fails", async () => {
    fetchMock.mockRejectedValue(new Error("offline"));
    expect(await registerCardPaymentAction(idle, form(payment))).toEqual({ status: "error", message: "Error de conexión", errors: {} });
  });
});
