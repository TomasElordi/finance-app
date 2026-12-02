import { describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({ serverFetch: vi.fn() }));
vi.mock("next/cache", () => ({ revalidateTag: vi.fn(), refresh: vi.fn() }));

import { refresh, revalidateTag } from "next/cache";
import { serverFetch } from "@/src/shared/lib/api";
import { deleteBudgetAction } from "./delete-budget";

const ID = "3f2b8c1e-9a4d-4e6f-8b7a-1c2d3e4f5a6b";

describe("deleteBudgetAction", () => {
  it("deletes the budget and refreshes budget data", async () => {
    vi.mocked(serverFetch).mockResolvedValue(null);
    await deleteBudgetAction(ID);
    expect(serverFetch).toHaveBeenCalledWith(`/budget/${ID}`, { method: "DELETE", auth: true });
    expect(revalidateTag).toHaveBeenCalledWith("budgets", {});
    expect(revalidateTag).toHaveBeenCalledWith("budget-summary", {});
    expect(refresh).toHaveBeenCalled();
  });

  it("refuses unsafe ids without calling the API", async () => {
    await expect(deleteBudgetAction("../account/x")).rejects.toThrow("Invalid API path parameter");
    expect(serverFetch).not.toHaveBeenCalled();
  });

  it("propagates request failures without refreshing", async () => {
    vi.mocked(serverFetch).mockRejectedValue(new Error("down"));
    await expect(deleteBudgetAction(ID)).rejects.toThrow("down");
    expect(revalidateTag).not.toHaveBeenCalled();
  });
});
