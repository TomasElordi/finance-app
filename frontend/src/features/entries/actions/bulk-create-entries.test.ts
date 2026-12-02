import { describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({ serverFetch: vi.fn() }));
vi.mock("next/cache", () => ({ revalidateTag: vi.fn(), refresh: vi.fn() }));

import { refresh, revalidateTag } from "next/cache";
import { serverFetch } from "@/src/shared/lib/api";
import { bulkCreateEntriesAction } from "./bulk-create-entries";

const fetchMock = vi.mocked(serverFetch);
const idle = { status: "idle" } as const;

function form(json?: string) {
  const data = new FormData();
  if (json !== undefined) data.append("entriesJson", json);
  return data;
}

describe("bulkCreateEntriesAction", () => {
  it("wraps the parsed array in { entries } and posts it to the bulk endpoint", async () => {
    fetchMock.mockResolvedValue({ success: true, message: "", data: [] });
    const entries = [{ title: "a" }, { title: "b" }];

    expect(await bulkCreateEntriesAction(idle, form(JSON.stringify(entries)))).toEqual({ status: "success" });
    expect(fetchMock).toHaveBeenCalledWith("/entry/bulk", {
      method: "POST",
      auth: true,
      body: JSON.stringify({ entries }),
    });
    expect(revalidateTag).toHaveBeenCalledWith("entries", {});
    expect(refresh).toHaveBeenCalled();
  });

  it.each([["{not json"], [""]])("rejects invalid JSON %j", async (json) => {
    expect(await bulkCreateEntriesAction(idle, form(json))).toEqual({
      status: "error",
      message: "El JSON no es válido.",
      errors: {},
    });
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("rejects a missing field as invalid JSON", async () => {
    expect((await bulkCreateEntriesAction(idle, form())).status).toBe("error");
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it.each([["[]"], ["{}"], ['"text"'], ["42"], ["null"]])("rejects %s (not a non-empty array)", async (json) => {
    expect(await bulkCreateEntriesAction(idle, form(json))).toEqual({
      status: "error",
      message: "El JSON debe ser un array con al menos un asiento.",
      errors: {},
    });
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("returns the API message on failure", async () => {
    fetchMock.mockResolvedValue({ success: false, message: "Asiento 2 inválido", data: [] });
    expect(await bulkCreateEntriesAction(idle, form("[{}]"))).toEqual({
      status: "error",
      message: "Asiento 2 inválido",
      errors: {},
    });
  });

  it("returns a connection error when the request throws", async () => {
    fetchMock.mockRejectedValue(new Error("down"));
    expect(await bulkCreateEntriesAction(idle, form("[{}]"))).toEqual({
      status: "error",
      message: "Error de conexión",
      errors: {},
    });
  });
});
