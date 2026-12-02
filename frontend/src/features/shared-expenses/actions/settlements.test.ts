import { describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({ serverFetch: vi.fn() }));
vi.mock("next/cache", () => ({ revalidateTag: vi.fn(), refresh: vi.fn() }));

import { serverFetch } from "@/src/shared/lib/api";
import { SharedSettlementInput } from "../types/shared";
import { createSettlementAction, deleteSettlementAction } from "./settlements";

const fetchMock = vi.mocked(serverFetch);
const G = "3f2b8c1e-9a4d-4e6f-8b7a-1c2d3e4f5a6b";
const S = "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee";
const input = { amount: 50 } as unknown as SharedSettlementInput;

describe("shared settlement actions", () => {
  it("creates a settlement in the group", async () => {
    fetchMock.mockResolvedValue({ success: true, message: "", data: { id: S } });
    expect(await createSettlementAction(G, input)).toEqual({ status: "success", data: { id: S } });
    expect(fetchMock).toHaveBeenCalledWith(`/shared-groups/${G}/settlements`, {
      method: "POST",
      auth: true,
      body: JSON.stringify(input),
    });
  });

  it("deletes a settlement", async () => {
    fetchMock.mockResolvedValue(null);
    expect(await deleteSettlementAction(G, S)).toEqual({ status: "success", data: null });
    expect(fetchMock).toHaveBeenCalledWith(`/shared-groups/${G}/settlements/${S}`, expect.objectContaining({ method: "DELETE" }));
  });

  it("returns a connection error when the request throws", async () => {
    fetchMock.mockRejectedValue(new Error("down"));
    expect(await createSettlementAction(G, input)).toEqual({ status: "error", message: "Error de conexión" });
  });

  it("never calls the API with unsafe ids", async () => {
    await createSettlementAction("1?x", input).catch(() => undefined);
    await deleteSettlementAction(G, "../../x").catch(() => undefined);
    expect(fetchMock).not.toHaveBeenCalled();
  });
});
