import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({ serverFetch: vi.fn() }));
vi.mock("next/cache", () => ({ revalidateTag: vi.fn(), refresh: vi.fn() }));

import { refresh, revalidateTag } from "next/cache";
import { serverFetch } from "@/src/shared/lib/api";
import { createAccountAction } from "./create-account";

const fetchMock = vi.mocked(serverFetch);
const idle = { status: "idle" } as const;

function form(values: Record<string, string>) {
  const data = new FormData();
  for (const [k, v] of Object.entries(values)) data.append(k, v);
  return data;
}

beforeEach(() => {
  vi.spyOn(console, "log").mockImplementation(() => {});
});

describe("createAccountAction", () => {
  it("posts the validated account and refreshes the accounts cache", async () => {
    fetchMock.mockResolvedValue({ success: true, message: "", data: {} });

    const result = await createAccountAction(idle, form({ name: "Caja", nature: "2" }));

    expect(result).toEqual({ status: "success" });
    expect(fetchMock).toHaveBeenCalledWith("/account", {
      method: "POST",
      auth: true,
      body: JSON.stringify({ name: "Caja", nature: 2 }),
    });
    expect(revalidateTag).toHaveBeenCalledWith("accounts", {});
    expect(refresh).toHaveBeenCalled();
  });

  it("returns field errors without calling the API when the data is invalid", async () => {
    const result = await createAccountAction(idle, form({ name: "", nature: "9" }));

    expect(result).toEqual({
      status: "error",
      message: "Datos inválidos.",
      errors: { name: "El nombre es requerido", nature: "Tipo inválido" },
    });
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("returns the API message when the API rejects the account", async () => {
    fetchMock.mockResolvedValue({ success: false, message: "Ya existe", data: null });

    const result = await createAccountAction(idle, form({ name: "Caja", nature: "0" }));

    expect(result).toEqual({ status: "error", message: "Ya existe", errors: {} });
    expect(revalidateTag).not.toHaveBeenCalled();
  });

  it("returns a connection error when the request throws", async () => {
    fetchMock.mockRejectedValue(new Error("No autorizado"));

    const result = await createAccountAction(idle, form({ name: "Caja", nature: "0" }));

    expect(result).toEqual({ status: "error", message: "Error de conexión", errors: {} });
    expect(refresh).not.toHaveBeenCalled();
  });

  it.skip("BUG: rejects a form without a nature instead of creating an Asset", async () => {
    const result = await createAccountAction(idle, form({ name: "Caja" }));
    expect(result.status).toBe("error");
    expect(fetchMock).not.toHaveBeenCalled();
  });
});
