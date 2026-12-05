import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({ serverFetch: vi.fn() }));
vi.mock("next/cache", () => ({ revalidateTag: vi.fn(), refresh: vi.fn() }));

import { refresh, revalidateTag } from "next/cache";
import { serverFetch } from "@/src/shared/lib/api";
import { createAccountAction } from "./create-account";

const fetchMock = vi.mocked(serverFetch);
const idle = { status: "idle" } as const;
const GROUP = "0b0e7c1a-3d4f-4a8e-9b1c-2d3e4f5a6b7c";
const NEW_GROUP = "9c8b7a6f-5e4d-4c3b-8a1f-0e9d8c7b6a5f";

function form(values: Record<string, string>) {
  const data = new FormData();
  for (const [k, v] of Object.entries(values)) data.append(k, v);
  return data;
}

beforeEach(() => {
  vi.resetAllMocks();
});

describe("createAccountAction", () => {
  it("posts the validated account in its rubro and refreshes the accounts cache", async () => {
    fetchMock.mockResolvedValue({ success: true, message: "", data: {} });

    const result = await createAccountAction(idle, form({ name: "Caja", nature: "2", group: GROUP }));

    expect(result).toEqual({ status: "success" });
    expect(fetchMock).toHaveBeenCalledWith("/account", {
      method: "POST",
      auth: true,
      body: JSON.stringify({ name: "Caja", nature: "Equity", groupId: GROUP }),
    });
    expect(revalidateTag).toHaveBeenCalledWith("accounts", {});
    expect(refresh).toHaveBeenCalled();
  });

  it("creates the new rubro first and puts the account in it", async () => {
    fetchMock
      .mockResolvedValueOnce({ success: true, message: "", data: { id: NEW_GROUP } })
      .mockResolvedValueOnce({ success: true, message: "", data: {} });

    const result = await createAccountAction(idle, form({ name: "Carnicería", nature: "4", group: "new", newGroupName: "Alimentos" }));

    expect(result).toEqual({ status: "success" });
    expect(fetchMock).toHaveBeenNthCalledWith(1, "/account-group", {
      method: "POST",
      auth: true,
      body: JSON.stringify({ name: "Alimentos", nature: "Expense" }),
    });
    expect(fetchMock).toHaveBeenNthCalledWith(2, "/account", {
      method: "POST",
      auth: true,
      body: JSON.stringify({ name: "Carnicería", nature: "Expense", groupId: NEW_GROUP }),
    });
  });

  it("stops when the new rubro is rejected", async () => {
    fetchMock.mockResolvedValueOnce({ success: false, message: "Ya existe el rubro", data: null });

    const result = await createAccountAction(idle, form({ name: "Carnicería", nature: "4", group: "new", newGroupName: "Alimentos" }));

    expect(result).toEqual({ status: "error", message: "Ya existe el rubro", errors: {} });
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  it("returns field errors without calling the API when the data is invalid", async () => {
    const result = await createAccountAction(idle, form({ name: "", nature: "9" }));

    expect(result).toEqual({
      status: "error",
      message: "Datos inválidos.",
      errors: { name: "El nombre es requerido", nature: "Tipo inválido", group: "Elegí un rubro", newGroupName: undefined },
    });
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("returns the API message when the API rejects the account", async () => {
    fetchMock.mockResolvedValue({ success: false, message: "Ya existe", data: null });

    const result = await createAccountAction(idle, form({ name: "Caja", nature: "0", group: GROUP }));

    expect(result).toEqual({ status: "error", message: "Ya existe", errors: {} });
    expect(revalidateTag).not.toHaveBeenCalled();
  });

  it("returns a connection error when the request throws", async () => {
    fetchMock.mockRejectedValue(new Error("No autorizado"));

    const result = await createAccountAction(idle, form({ name: "Caja", nature: "0", group: GROUP }));

    expect(result).toEqual({ status: "error", message: "Error de conexión", errors: {} });
    expect(refresh).not.toHaveBeenCalled();
  });

  it("rejects a form without a nature instead of creating an Asset", async () => {
    const result = await createAccountAction(idle, form({ name: "Caja", group: GROUP }));
    expect(result.status).toBe("error");
    expect(fetchMock).not.toHaveBeenCalled();
  });
});
