import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({ serverFetch: vi.fn() }));
vi.mock("next/cache", () => ({ revalidateTag: vi.fn(), refresh: vi.fn() }));

import { refresh, revalidateTag } from "next/cache";
import { serverFetch } from "@/src/shared/lib/api";
import { deleteAccountAction } from "./delete-account";

const fetchMock = vi.mocked(serverFetch);
const idle = { status: "idle" } as const;
const ID = "3f2b8c1e-9a4d-4e6f-8b7a-1c2d3e4f5a6b";

function form(values: Record<string, string>) {
  const data = new FormData();
  for (const [k, v] of Object.entries(values)) data.append(k, v);
  return data;
}

beforeEach(() => {
  vi.spyOn(console, "log").mockImplementation(() => {});
});

describe("deleteAccountAction", () => {
  it("deletes the account by id and refreshes the cache", async () => {
    fetchMock.mockResolvedValue(null);

    expect(await deleteAccountAction(idle, form({ id: ID }))).toEqual({ status: "success" });
    expect(fetchMock).toHaveBeenCalledWith(`/account/${ID}`, { method: "DELETE", auth: true });
    expect(revalidateTag).toHaveBeenCalledWith("accounts", {});
    expect(refresh).toHaveBeenCalled();
  });

  it("requires an id", async () => {
    expect(await deleteAccountAction(idle, form({}))).toEqual({
      status: "error",
      message: "ID requerido",
      errors: {},
    });
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it.each(["../../auth/mcp/revoke", "1?x=y", `${ID}/x`])(
    "never calls the API with an unsafe id (%s)",
    async (id) => {
      const result = await deleteAccountAction(idle, form({ id }));
      expect(result.status).toBe("error");
      expect(fetchMock).not.toHaveBeenCalled();
    },
  );

  it("returns the API message on failure", async () => {
    fetchMock.mockResolvedValue({ success: false, message: "Tiene movimientos", data: null });
    expect(await deleteAccountAction(idle, form({ id: ID }))).toEqual({
      status: "error",
      message: "Tiene movimientos",
      errors: {},
    });
    expect(revalidateTag).not.toHaveBeenCalled();
  });

  it("returns a connection error when the request throws", async () => {
    fetchMock.mockRejectedValue(new Error("down"));
    expect(await deleteAccountAction(idle, form({ id: ID }))).toEqual({
      status: "error",
      message: "Error de conexión",
      errors: {},
    });
  });
});
