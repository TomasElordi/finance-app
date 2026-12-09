import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({ serverFetch: vi.fn() }));
vi.mock("next/cache", () => ({ revalidateTag: vi.fn(), refresh: vi.fn() }));

import { refresh, revalidateTag } from "next/cache";
import { serverFetch } from "@/src/shared/lib/api";
import { createEntryAction } from "./create-entry";

const fetchMock = vi.mocked(serverFetch);
const idle = { status: "idle" } as const;

function form(values: Record<string, string>) {
  const data = new FormData();
  for (const [k, v] of Object.entries(values)) data.append(k, v);
  return data;
}

const validForm = () =>
  form({
    title: "Sueldo",
    description: "",
    date: "2026-11-28",
    "entryLines.0.accountId": "bank",
    "entryLines.0.amount": "1500.5",
    "entryLines.0.type": "Debit",
    "entryLines.1.accountId": "salary",
    "entryLines.1.amount": "1500.5",
    "entryLines.1.type": "Credit",
  });

beforeEach(() => {
  vi.spyOn(console, "log").mockImplementation(() => {});
});

describe("createEntryAction", () => {
  it("collects the indexed lines, sends the date as UTC midnight and refreshes dependents", async () => {
    fetchMock.mockResolvedValue({ success: true, message: "", data: {} });

    expect(await createEntryAction(idle, validForm())).toEqual({ status: "success" });

    expect(fetchMock).toHaveBeenCalledWith("/entry", expect.objectContaining({ method: "POST", auth: true }));
    const body = JSON.parse(fetchMock.mock.calls[0][1]!.body as string);
    expect(body).toEqual({
      title: "Sueldo",
      date: "2026-11-28T00:00:00.000Z",
      entryLines: [
        { accountId: "bank", amount: 1500.5, type: "Debit" },
        { accountId: "salary", amount: 1500.5, type: "Credit" },
      ],
    });
    expect(vi.mocked(revalidateTag).mock.calls.map(([t]) => t).sort()).toEqual([
      "accounts",
      "budget-summary",
      "cashflow",
      "entries",
      "reports",
    ]);
    expect(refresh).toHaveBeenCalled();
  });

  it("stops collecting lines at the first missing index", async () => {
    fetchMock.mockResolvedValue({ success: true, message: "", data: {} });
    const data = validForm();
    data.append("entryLines.3.accountId", "ignored");
    data.append("entryLines.3.amount", "1");
    data.append("entryLines.3.type", "Debit");

    await createEntryAction(idle, data);

    const body = JSON.parse(fetchMock.mock.calls[0][1]!.body as string);
    expect(body.entryLines).toHaveLength(2);
  });

  it("returns field errors without calling the API", async () => {
    const result = await createEntryAction(idle, form({ title: "", date: "", "entryLines.0.accountId": "a" }));
    expect(result).toMatchObject({
      status: "error",
      message: "Datos inválidos.",
      errors: { title: "El título es requerido", date: "La fecha es requerida" },
    });
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("requires at least two lines", async () => {
    const result = await createEntryAction(idle, form({ title: "x", date: "2026-11-28" }));
    expect(result).toMatchObject({ status: "error", errors: { entryLines: "Se necesitan al menos 2 líneas" } });
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("returns the API message on failure", async () => {
    fetchMock.mockResolvedValue({ success: false, message: "El asiento no balancea", data: null });
    expect(await createEntryAction(idle, validForm())).toEqual({
      status: "error",
      message: "El asiento no balancea",
      errors: {},
    });
    expect(refresh).not.toHaveBeenCalled();
  });

  it("returns a connection error when the request throws", async () => {
    fetchMock.mockRejectedValue(new Error("down"));
    expect(await createEntryAction(idle, validForm())).toEqual({
      status: "error",
      message: "Error de conexión",
      errors: {},
    });
  });
});
