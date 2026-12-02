import { describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({ serverFetch: vi.fn() }));
vi.mock("next/cache", () => ({ revalidateTag: vi.fn(), refresh: vi.fn() }));

import { refresh, revalidateTag } from "next/cache";
import { serverFetch } from "@/src/shared/lib/api";
import { CardItemInput } from "../types/card";
import { saveCardItemAction } from "./save-card-item";

const fetchMock = vi.mocked(serverFetch);
const ID = "3f2b8c1e-9a4d-4e6f-8b7a-1c2d3e4f5a6b";
const input = { description: "Heladera" } as unknown as CardItemInput;

describe("saveCardItemAction", () => {
  it("creates an item with POST when there is no id", async () => {
    fetchMock.mockResolvedValue({ success: true, message: "", data: {} });

    expect(await saveCardItemAction(input)).toEqual({ status: "success" });
    expect(fetchMock).toHaveBeenCalledWith("/card/items", {
      method: "POST",
      auth: true,
      body: JSON.stringify(input),
    });
    expect(revalidateTag).toHaveBeenCalledWith("card-items", {});
    expect(refresh).toHaveBeenCalled();
  });

  it("updates the item with PUT when an id is given", async () => {
    fetchMock.mockResolvedValue({ success: true, message: "", data: {} });
    await saveCardItemAction(input, ID);
    expect(fetchMock).toHaveBeenCalledWith(`/card/items/${ID}`, {
      method: "PUT",
      auth: true,
      body: JSON.stringify(input),
    });
  });

  it("returns the API message on failure", async () => {
    fetchMock.mockResolvedValue({ success: false, message: "Cuotas inválidas", data: null });
    expect(await saveCardItemAction(input)).toEqual({ status: "error", message: "Cuotas inválidas", errors: {} });
    expect(revalidateTag).not.toHaveBeenCalled();
  });

  it("treats an empty response as an error", async () => {
    fetchMock.mockResolvedValue(null);
    expect(await saveCardItemAction(input)).toEqual({ status: "error", message: "Error al guardar", errors: {} });
  });

  it("returns a connection error when the request throws", async () => {
    fetchMock.mockRejectedValue(new Error("down"));
    expect(await saveCardItemAction(input)).toEqual({ status: "error", message: "Error de conexión", errors: {} });
  });

  it("returns an error without calling the API for an unsafe id", async () => {
    expect((await saveCardItemAction(input, "../../x")).status).toBe("error");
    expect(fetchMock).not.toHaveBeenCalled();
  });
});
