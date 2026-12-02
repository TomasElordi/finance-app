import { describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({ serverFetch: vi.fn() }));
vi.mock("next/cache", () => ({ revalidateTag: vi.fn(), refresh: vi.fn() }));

import { refresh, revalidateTag } from "next/cache";
import { serverFetch } from "@/src/shared/lib/api";
import { runSharedRequest } from "./run";

const fetchMock = vi.mocked(serverFetch);

describe("runSharedRequest", () => {
  it("prefixes the path with /shared-groups, sends the JSON body and returns the data", async () => {
    fetchMock.mockResolvedValue({ success: true, message: "", data: { id: "g1" } });

    expect(await runSharedRequest("/join", "POST", { code: "ABC" })).toEqual({
      status: "success",
      data: { id: "g1" },
    });
    expect(fetchMock).toHaveBeenCalledWith("/shared-groups/join", {
      method: "POST",
      auth: true,
      body: JSON.stringify({ code: "ABC" }),
    });
    expect(revalidateTag).toHaveBeenCalledWith("shared-expenses", {});
    expect(refresh).toHaveBeenCalled();
  });

  it("sends no body when none is given", async () => {
    fetchMock.mockResolvedValue(null);
    await runSharedRequest("/g/x", "DELETE");
    expect(fetchMock.mock.calls[0][1]).toEqual({ method: "DELETE", auth: true, body: undefined });
  });

  it("treats 204 (null) as success with null data", async () => {
    fetchMock.mockResolvedValue(null);
    expect(await runSharedRequest("/g", "DELETE")).toEqual({ status: "success", data: null });
  });

  it("returns the API message on failure without refreshing", async () => {
    fetchMock.mockResolvedValue({ success: false, message: "Código inválido", data: null });
    expect(await runSharedRequest("/join", "POST", {})).toEqual({ status: "error", message: "Código inválido" });
    expect(revalidateTag).not.toHaveBeenCalled();
    expect(refresh).not.toHaveBeenCalled();
  });

  it("falls back to a default message", async () => {
    fetchMock.mockResolvedValue({ success: false });
    expect(await runSharedRequest("", "POST", {})).toEqual({ status: "error", message: "Ocurrió un error" });
  });

  it("returns a connection error when the request throws", async () => {
    fetchMock.mockRejectedValue(new Error("down"));
    expect(await runSharedRequest("", "POST", {})).toEqual({ status: "error", message: "Error de conexión" });
  });
});
