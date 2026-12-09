import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({ serverFetch: vi.fn() }));
vi.mock("next/cache", () => ({ revalidateTag: vi.fn(), refresh: vi.fn() }));

import { refresh, revalidateTag } from "next/cache";
import { serverFetch } from "@/src/shared/lib/api";
import {
  confirmCashflowEventAction,
  deleteCashflowEventAction,
  replicateCashflowEventsAction,
  saveCashflowEventAction,
} from "./event-actions";
import { setCashCushionAction, setExpectedDayAction } from "./settings-actions";

const fetchMock = vi.mocked(serverFetch);
const idle = { status: "idle" } as const;
const ID = "3f2b8c1e-9a4d-4e6f-8b7a-1c2d3e4f5a6b";
const OTHER = "0b0e7c1a-3d4f-4a8e-9b1c-2d3e4f5a6b7c";

function form(values: Record<string, string>) {
  const data = new FormData();
  for (const [k, v] of Object.entries(values)) data.append(k, v);
  return data;
}

const event = { date: "2026-12-18", title: "Aguinaldo", amount: "5000", type: "Inflow", accountId: ID, counterpartAccountId: "" };

beforeEach(() => {
  vi.resetAllMocks();
  fetchMock.mockResolvedValue({ success: true, message: "", data: {} });
});

describe("saveCashflowEventAction", () => {
  it("creates an event and refreshes the cash flow", async () => {
    expect(await saveCashflowEventAction(idle, form({ ...event, repeats: "on" }))).toEqual({ status: "success" });
    expect(fetchMock).toHaveBeenCalledWith("/cashflow/events", {
      method: "POST",
      auth: true,
      body: JSON.stringify({ date: "2026-12-18", title: "Aguinaldo", amount: 5000, type: "Inflow", accountId: ID, counterpartAccountId: null, repeats: true }),
    });
    expect(revalidateTag).toHaveBeenCalledWith("cashflow", {});
    expect(refresh).toHaveBeenCalled();
  });

  it("updates the event when the form has its id", async () => {
    await saveCashflowEventAction(idle, form({ ...event, id: OTHER }));
    expect(fetchMock).toHaveBeenCalledWith(`/cashflow/events/${OTHER}`, expect.objectContaining({ method: "PUT" }));
  });

  it("returns the first validation error without calling the API", async () => {
    const result = await saveCashflowEventAction(idle, form({ ...event, amount: "0" }));
    expect(result.status).toBe("error");
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("returns the API message on failure", async () => {
    fetchMock.mockResolvedValue({ success: false, message: "La cuenta no existe.", data: null });
    expect(await saveCashflowEventAction(idle, form(event))).toEqual({ status: "error", message: "La cuenta no existe.", errors: {} });
    expect(refresh).not.toHaveBeenCalled();
  });

  it("returns a connection error when the request throws", async () => {
    fetchMock.mockRejectedValue(new Error("down"));
    expect(await saveCashflowEventAction(idle, form(event))).toEqual({ status: "error", message: "Error de conexión", errors: {} });
  });
});

describe("confirmCashflowEventAction", () => {
  it("books the event and refreshes everything derived from entries", async () => {
    await confirmCashflowEventAction(idle, form({ id: ID, date: "2026-12-17", counterpartAccountId: OTHER }));
    expect(fetchMock).toHaveBeenCalledWith(`/cashflow/events/${ID}/confirm`, {
      method: "POST",
      auth: true,
      body: JSON.stringify({ date: "2026-12-17", counterpartAccountId: OTHER }),
    });
    for (const tag of ["cashflow", "entries", "accounts", "reports", "budget-summary"]) expect(revalidateTag).toHaveBeenCalledWith(tag, {});
  });

  it("requires the counterpart", async () => {
    const result = await confirmCashflowEventAction(idle, form({ id: ID, date: "2026-12-17", counterpartAccountId: "" }));
    expect(result.status).toBe("error");
    expect(fetchMock).not.toHaveBeenCalled();
  });
});

describe("deleteCashflowEventAction", () => {
  it("deletes by id and rejects anything that isn't a UUID", async () => {
    await deleteCashflowEventAction(ID);
    expect(fetchMock).toHaveBeenCalledWith(`/cashflow/events/${ID}`, { method: "DELETE", auth: true });
    expect((await deleteCashflowEventAction("../oauth")).status).toBe("error");
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });
});

describe("replicateCashflowEventsAction", () => {
  it("posts the period as query params", async () => {
    await replicateCashflowEventsAction(2027, 1);
    expect(fetchMock).toHaveBeenCalledWith("/cashflow/events/replicate-previous?year=2027&month=1", { method: "POST", auth: true });
  });

  it("rejects a non-integer period without calling the API", async () => {
    const result = await replicateCashflowEventsAction(2027, "1&x=1" as unknown as number);
    expect(result.status).toBe("error");
    expect(fetchMock).not.toHaveBeenCalled();
  });
});

describe("settings actions", () => {
  it("sets and clears the cushion", async () => {
    await setCashCushionAction(idle, form({ cashCushion: "100000" }));
    expect(fetchMock).toHaveBeenLastCalledWith("/cashflow/settings", { method: "PUT", auth: true, body: JSON.stringify({ cashCushion: 100000 }) });
    await setCashCushionAction(idle, form({ cashCushion: "" }));
    expect(fetchMock).toHaveBeenLastCalledWith("/cashflow/settings", { method: "PUT", auth: true, body: JSON.stringify({ cashCushion: null }) });
  });

  it("sets an account's expected day and refreshes accounts too", async () => {
    await setExpectedDayAction(ID, "10");
    expect(fetchMock).toHaveBeenCalledWith(`/account/${ID}/expected-day`, { method: "PUT", auth: true, body: JSON.stringify({ expectedDay: 10 }) });
    expect(revalidateTag).toHaveBeenCalledWith("accounts", {});
  });

  it("rejects an invalid day or account id", async () => {
    expect((await setExpectedDayAction(ID, "32")).status).toBe("error");
    expect((await setExpectedDayAction("x", "3")).status).toBe("error");
    expect(fetchMock).not.toHaveBeenCalled();
  });
});

describe("setCardStatementPaidAction", () => {
  it("marks the statement as paid and refreshes the cash flow", async () => {
    const { setCardStatementPaidAction } = await import("./card-statement-actions");
    expect(await setCardStatementPaidAction(ID, 2026, 12, true)).toEqual({ status: "success" });
    expect(fetchMock).toHaveBeenCalledWith(`/card/cards/${ID}/statements/2026/12/paid`, {
      method: "PUT",
      auth: true,
      body: JSON.stringify({ paid: true }),
    });
    expect(revalidateTag).toHaveBeenCalledWith("cashflow", {});
  });

  it("rejects a bad card id or period without calling the API", async () => {
    const { setCardStatementPaidAction } = await import("./card-statement-actions");
    expect((await setCardStatementPaidAction("../x", 2026, 12, true)).status).toBe("error");
    expect((await setCardStatementPaidAction(ID, 2026, 13, true)).status).toBe("error");
    expect((await setCardStatementPaidAction(ID, 2026.5, 1, false)).status).toBe("error");
    expect(fetchMock).not.toHaveBeenCalled();
  });
});
