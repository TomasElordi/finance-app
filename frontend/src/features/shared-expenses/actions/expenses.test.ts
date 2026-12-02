import { describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({ serverFetch: vi.fn() }));
vi.mock("next/cache", () => ({ revalidateTag: vi.fn(), refresh: vi.fn() }));

import { serverFetch } from "@/src/shared/lib/api";
import { SharedExpenseInput } from "../types/shared";
import { deleteExpenseAction, saveExpenseAction } from "./expenses";

const fetchMock = vi.mocked(serverFetch);
const G = "3f2b8c1e-9a4d-4e6f-8b7a-1c2d3e4f5a6b";
const E = "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee";
const input = { description: "Super", amount: 100 } as unknown as SharedExpenseInput;

describe("shared expense actions", () => {
  it("creates an expense with POST when there is no expense id", async () => {
    fetchMock.mockResolvedValue({ success: true, message: "", data: { id: E } });
    expect(await saveExpenseAction(G, input)).toEqual({ status: "success", data: { id: E } });
    expect(fetchMock).toHaveBeenCalledWith(`/shared-groups/${G}/expenses`, {
      method: "POST",
      auth: true,
      body: JSON.stringify(input),
    });
  });

  it("updates an expense with PUT when an expense id is given", async () => {
    fetchMock.mockResolvedValue({ success: true, message: "", data: { id: E } });
    await saveExpenseAction(G, input, E);
    expect(fetchMock).toHaveBeenCalledWith(`/shared-groups/${G}/expenses/${E}`, expect.objectContaining({ method: "PUT" }));
  });

  it("deletes an expense", async () => {
    fetchMock.mockResolvedValue(null);
    expect(await deleteExpenseAction(G, E)).toEqual({ status: "success", data: null });
    expect(fetchMock).toHaveBeenCalledWith(`/shared-groups/${G}/expenses/${E}`, {
      method: "DELETE",
      auth: true,
      body: undefined,
    });
  });

  it("returns the API message on failure", async () => {
    fetchMock.mockResolvedValue({ success: false, message: "Reparto inválido", data: null });
    expect(await saveExpenseAction(G, input)).toEqual({ status: "error", message: "Reparto inválido" });
  });

  it.each([
    ["an unsafe group id", () => saveExpenseAction("../other", input)],
    ["an unsafe expense id", () => saveExpenseAction(G, input, `${E}/x`)],
    ["an unsafe id on delete", () => deleteExpenseAction(G, "..")],
  ])("never calls the API with %s", async (_label, run) => {
    await run().catch(() => undefined);
    expect(fetchMock).not.toHaveBeenCalled();
  });
});
