import { describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({ serverFetch: vi.fn() }));
vi.mock("next/cache", () => ({ revalidateTag: vi.fn(), refresh: vi.fn() }));

import { refresh, revalidateTag } from "next/cache";
import { serverFetch } from "@/src/shared/lib/api";
import { deleteCardItemAction } from "./delete-card-item";

const fetchMock = vi.mocked(serverFetch);
const ID = "3f2b8c1e-9a4d-4e6f-8b7a-1c2d3e4f5a6b";

describe("deleteCardItemAction", () => {
  it("deletes the item and treats 204 (null) as success", async () => {
    fetchMock.mockResolvedValue(null);

    expect(await deleteCardItemAction(ID)).toEqual({ status: "success" });
    expect(fetchMock).toHaveBeenCalledWith(`/card/items/${ID}`, { method: "DELETE", auth: true });
    expect(revalidateTag).toHaveBeenCalledWith("card-items", {});
    expect(refresh).toHaveBeenCalled();
  });

  it("stops a recurring item from a given month instead of deleting it", async () => {
    fetchMock.mockResolvedValue(null);
    await deleteCardItemAction(ID, { year: 2026, month: 12 });
    expect(fetchMock).toHaveBeenCalledWith(`/card/items/${ID}?fromYear=2026&fromMonth=12`, {
      method: "DELETE",
      auth: true,
    });
  });

  it("returns the API message on failure", async () => {
    fetchMock.mockResolvedValue({ success: false, message: "No existe", data: null });
    expect(await deleteCardItemAction(ID)).toEqual({ status: "error", message: "No existe", errors: {} });
    expect(revalidateTag).not.toHaveBeenCalled();
  });

  it("returns a connection error when the request throws", async () => {
    fetchMock.mockRejectedValue(new Error("down"));
    expect(await deleteCardItemAction(ID)).toEqual({ status: "error", message: "Error de conexión", errors: {} });
  });

  it.each([
    ["an unsafe id", "../people", undefined],
    ["an unsafe month", ID, { year: 2026, month: "1&x=y" as unknown as number }],
  ])("returns an error without calling the API for %s", async (_label, id, from) => {
    const result = await deleteCardItemAction(id, from);
    expect(result.status).toBe("error");
    expect(fetchMock).not.toHaveBeenCalled();
  });
});
