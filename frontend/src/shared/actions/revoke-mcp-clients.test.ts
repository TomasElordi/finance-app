import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({ serverFetch: vi.fn() }));

import { serverFetch } from "@/src/shared/lib/api";
import { revokeMcpClientsAction } from "./revoke-mcp-clients";

const fetchMock = vi.mocked(serverFetch);

beforeEach(() => {
  vi.spyOn(console, "log").mockImplementation(() => {});
});

describe("revokeMcpClientsAction", () => {
  it("revokes every MCP client and returns how many were disconnected", async () => {
    fetchMock.mockResolvedValue({ success: true, message: "", data: { clients: 3 } });
    expect(await revokeMcpClientsAction()).toEqual({ status: "success", clients: 3 });
    expect(fetchMock).toHaveBeenCalledWith("/auth/mcp/revoke", { method: "POST" });
  });

  it("returns an error when the API fails or answers with nothing", async () => {
    fetchMock.mockResolvedValueOnce({ success: false, message: "x", data: null });
    expect(await revokeMcpClientsAction()).toEqual({
      status: "error",
      message: "No se pudieron desconectar los clientes.",
    });
    fetchMock.mockResolvedValueOnce(null);
    expect((await revokeMcpClientsAction()).status).toBe("error");
  });

  it("returns a connection error when the request throws", async () => {
    fetchMock.mockRejectedValue(new Error("No autorizado"));
    expect(await revokeMcpClientsAction()).toEqual({ status: "error", message: "Error de conexión" });
  });
});
