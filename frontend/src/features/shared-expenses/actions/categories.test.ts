import { describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({ serverFetch: vi.fn() }));
vi.mock("next/cache", () => ({ revalidateTag: vi.fn(), refresh: vi.fn() }));

import { serverFetch } from "@/src/shared/lib/api";
import { createCategoryAction, deleteCategoryAction } from "./categories";

const fetchMock = vi.mocked(serverFetch);
const G = "3f2b8c1e-9a4d-4e6f-8b7a-1c2d3e4f5a6b";
const C = "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee";

describe("shared category actions", () => {
  it("creates a category in the group", async () => {
    fetchMock.mockResolvedValue({ success: true, message: "", data: { id: C, name: "Super" } });
    expect(await createCategoryAction(G, "Super")).toEqual({ status: "success", data: { id: C, name: "Super" } });
    expect(fetchMock).toHaveBeenCalledWith(`/shared-groups/${G}/categories`, {
      method: "POST",
      auth: true,
      body: JSON.stringify({ name: "Super" }),
    });
  });

  it("deletes a category", async () => {
    fetchMock.mockResolvedValue(null);
    expect(await deleteCategoryAction(G, C)).toEqual({ status: "success", data: null });
    expect(fetchMock).toHaveBeenCalledWith(`/shared-groups/${G}/categories/${C}`, expect.objectContaining({ method: "DELETE" }));
  });

  it("returns the API message on failure", async () => {
    fetchMock.mockResolvedValue({ success: false, message: "En uso", data: null });
    expect(await deleteCategoryAction(G, C)).toEqual({ status: "error", message: "En uso" });
  });

  it("never calls the API with unsafe ids", async () => {
    await createCategoryAction("../x", "a").catch(() => undefined);
    await deleteCategoryAction(G, "#").catch(() => undefined);
    expect(fetchMock).not.toHaveBeenCalled();
  });
});
