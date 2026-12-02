import { describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({ serverFetch: vi.fn() }));
vi.mock("next/cache", () => ({ revalidateTag: vi.fn(), refresh: vi.fn() }));

import { refresh, revalidateTag } from "next/cache";
import { serverFetch } from "@/src/shared/lib/api";
import { upsertBudgetsAction } from "./upsert-budgets";

const fetchMock = vi.mocked(serverFetch);
const items = [
  { accountId: "a1", year: 2026, month: 11, amount: 1000 },
  { accountId: "a2", year: 2026, month: 11, amount: 0 },
];

describe("upsertBudgetsAction", () => {
  it("posts every item to the bulk endpoint and refreshes budget data", async () => {
    fetchMock.mockResolvedValue({ success: true, message: "", data: [] });

    expect(await upsertBudgetsAction(items)).toEqual({ status: "success" });
    expect(fetchMock).toHaveBeenCalledWith("/budget/bulk", {
      method: "POST",
      auth: true,
      body: JSON.stringify(items),
    });
    expect(revalidateTag).toHaveBeenCalledWith("budgets", {});
    expect(revalidateTag).toHaveBeenCalledWith("budget-summary", {});
    expect(refresh).toHaveBeenCalled();
  });

  it("returns the API message on failure", async () => {
    fetchMock.mockResolvedValue({ success: false, message: "Cuenta inválida", data: [] });
    expect(await upsertBudgetsAction(items)).toEqual({ status: "error", message: "Cuenta inválida", errors: {} });
    expect(revalidateTag).not.toHaveBeenCalled();
  });

  it("returns a connection error when the request throws", async () => {
    fetchMock.mockRejectedValue(new Error("down"));
    expect(await upsertBudgetsAction(items)).toEqual({ status: "error", message: "Error de conexión", errors: {} });
  });
});
