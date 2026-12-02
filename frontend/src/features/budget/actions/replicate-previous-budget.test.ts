import { describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({ serverFetch: vi.fn() }));
vi.mock("next/cache", () => ({ revalidateTag: vi.fn(), refresh: vi.fn() }));

import { refresh, revalidateTag } from "next/cache";
import { serverFetch } from "@/src/shared/lib/api";
import { replicatePreviousBudgetAction } from "./replicate-previous-budget";

const fetchMock = vi.mocked(serverFetch);

describe("replicatePreviousBudgetAction", () => {
  it("posts the year and month as query params and refreshes budget data", async () => {
    fetchMock.mockResolvedValue({ success: true, message: "", data: [] });

    expect(await replicatePreviousBudgetAction(2026, 11)).toEqual({ status: "success" });
    expect(fetchMock).toHaveBeenCalledWith("/budget/replicate-previous?year=2026&month=11", {
      method: "POST",
      auth: true,
    });
    expect(revalidateTag).toHaveBeenCalledWith("budgets", {});
    expect(revalidateTag).toHaveBeenCalledWith("budget-summary", {});
    expect(refresh).toHaveBeenCalled();
  });

  it("returns the API message on failure", async () => {
    fetchMock.mockResolvedValue({ success: false, message: "Sin presupuesto anterior", data: [] });
    expect(await replicatePreviousBudgetAction(2026, 11)).toEqual({
      status: "error",
      message: "Sin presupuesto anterior",
      errors: {},
    });
    expect(refresh).not.toHaveBeenCalled();
  });

  it("returns a connection error when the request throws", async () => {
    fetchMock.mockRejectedValue(new Error("down"));
    expect(await replicatePreviousBudgetAction(2026, 11)).toEqual({
      status: "error",
      message: "Error de conexión",
      errors: {},
    });
  });

  it("returns an error without calling the API for a non-integer period", async () => {
    const result = await replicatePreviousBudgetAction(2026, "11&x=1" as unknown as number);
    expect(result.status).toBe("error");
    expect(fetchMock).not.toHaveBeenCalled();
  });
});
