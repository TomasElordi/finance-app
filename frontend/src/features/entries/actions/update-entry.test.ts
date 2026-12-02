import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({ serverFetch: vi.fn() }));
vi.mock("next/cache", () => ({ revalidateTag: vi.fn(), refresh: vi.fn() }));

import { refresh, revalidateTag } from "next/cache";
import { serverFetch } from "@/src/shared/lib/api";
import { updateEntryAction } from "./update-entry";

const fetchMock = vi.mocked(serverFetch);
const idle = { status: "idle" } as const;
const ID = "3f2b8c1e-9a4d-4e6f-8b7a-1c2d3e4f5a6b";

function form(values: Record<string, string>) {
  const data = new FormData();
  for (const [k, v] of Object.entries(values)) data.append(k, v);
  return data;
}

const fields = {
  title: "Alquiler",
  description: "Noviembre",
  date: "2026-11-01",
  "entryLines.0.accountId": "rent",
  "entryLines.0.amount": "500",
  "entryLines.0.type": "Debit",
  "entryLines.1.accountId": "bank",
  "entryLines.1.amount": "500",
  "entryLines.1.type": "Credit",
};

beforeEach(() => {
  vi.spyOn(console, "log").mockImplementation(() => {});
});

describe("updateEntryAction", () => {
  it("PUTs the validated entry to its id and refreshes dependents", async () => {
    fetchMock.mockResolvedValue({ success: true, message: "", data: {} });

    expect(await updateEntryAction(idle, form({ id: ID, ...fields }))).toEqual({ status: "success" });

    const [path, init] = fetchMock.mock.calls[0];
    expect(path).toBe(`/entry/${ID}`);
    expect(init).toMatchObject({ method: "PUT", auth: true });
    expect(JSON.parse(init!.body as string)).toEqual({
      title: "Alquiler",
      description: "Noviembre",
      date: "2026-11-01T00:00:00.000Z",
      entryLines: [
        { accountId: "rent", amount: 500, type: "Debit" },
        { accountId: "bank", amount: 500, type: "Credit" },
      ],
    });
    expect(revalidateTag).toHaveBeenCalledWith("entries", {});
    expect(refresh).toHaveBeenCalled();
  });

  it("requires an id", async () => {
    expect(await updateEntryAction(idle, form(fields))).toEqual({ status: "error", message: "ID requerido", errors: {} });
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("validates the entry before calling the API", async () => {
    const result = await updateEntryAction(idle, form({ id: ID, ...fields, title: "" }));
    expect(result).toMatchObject({ status: "error", errors: { title: "El título es requerido" } });
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("never calls the API with an unsafe id", async () => {
    const result = await updateEntryAction(idle, form({ id: "../account", ...fields }));
    expect(result).toEqual({ status: "error", message: "Error de conexión", errors: {} });
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("returns the API message on failure", async () => {
    fetchMock.mockResolvedValue({ success: false, message: "Mes cerrado", data: null });
    expect(await updateEntryAction(idle, form({ id: ID, ...fields }))).toEqual({
      status: "error",
      message: "Mes cerrado",
      errors: {},
    });
  });

  it("returns a connection error when the request throws", async () => {
    fetchMock.mockRejectedValue(new Error("down"));
    expect((await updateEntryAction(idle, form({ id: ID, ...fields }))).status).toBe("error");
  });
});
