import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({ serverFetch: vi.fn() }));
vi.mock("next/cache", () => ({ revalidateTag: vi.fn(), refresh: vi.fn() }));

import { refresh, revalidateTag } from "next/cache";
import { serverFetch } from "@/src/shared/lib/api";
import {
  createRubroAction,
  deleteRubroAction,
  mergeRubroAction,
  renameRubroAction,
  setRubroArchivedAction,
  setRubroCashAction,
  updateAccountAction,
} from "./rubro-actions";

const fetchMock = vi.mocked(serverFetch);
const idle = { status: "idle" } as const;
const ID = "3f2b8c1e-9a4d-4e6f-8b7a-1c2d3e4f5a6b";
const OTHER = "0b0e7c1a-3d4f-4a8e-9b1c-2d3e4f5a6b7c";

function form(values: Record<string, string>) {
  const data = new FormData();
  for (const [k, v] of Object.entries(values)) data.append(k, v);
  return data;
}

beforeEach(() => {
  vi.resetAllMocks();
  fetchMock.mockResolvedValue({ success: true, message: "", data: {} });
});

describe("rubro actions", () => {
  it("creates a rubro with the nature's name and refreshes accounts, budgets and reports", async () => {
    expect(await createRubroAction(idle, form({ name: " Alimentos ", nature: "4" }))).toEqual({ status: "success" });
    expect(fetchMock).toHaveBeenCalledWith("/account-group", {
      method: "POST",
      auth: true,
      body: JSON.stringify({ name: "Alimentos", nature: "Expense" }),
    });
    for (const tag of ["accounts", "budgets", "budget-summary", "reports"]) expect(revalidateTag).toHaveBeenCalledWith(tag, {});
    expect(refresh).toHaveBeenCalled();
  });

  it("renames a rubro", async () => {
    await renameRubroAction(idle, form({ id: ID, name: "Comida" }));
    expect(fetchMock).toHaveBeenCalledWith(`/account-group/${ID}`, { method: "PUT", auth: true, body: JSON.stringify({ name: "Comida" }) });
  });

  it("merges a rubro into another", async () => {
    await mergeRubroAction(idle, form({ id: ID, targetGroupId: OTHER }));
    expect(fetchMock).toHaveBeenCalledWith(`/account-group/${ID}/merge`, {
      method: "POST",
      auth: true,
      body: JSON.stringify({ targetGroupId: OTHER }),
    });
  });

  it("deletes a rubro", async () => {
    fetchMock.mockResolvedValue(null);
    expect(await deleteRubroAction(idle, form({ id: ID }))).toEqual({ status: "success" });
    expect(fetchMock).toHaveBeenCalledWith(`/account-group/${ID}`, { method: "DELETE", auth: true });
  });

  it("archives and unarchives a rubro", async () => {
    expect(await setRubroArchivedAction(ID, true)).toEqual({ status: "success" });
    expect(fetchMock).toHaveBeenLastCalledWith(`/account-group/${ID}/archive`, { method: "POST", auth: true });
    expect(await setRubroArchivedAction(ID, false)).toEqual({ status: "success" });
    expect(fetchMock).toHaveBeenLastCalledWith(`/account-group/${ID}/unarchive`, { method: "POST", auth: true });
    for (const tag of ["accounts", "budgets", "budget-summary", "reports"]) expect(revalidateTag).toHaveBeenCalledWith(tag, {});
  });

  it("returns the API message when archiving a rubro with accounts", async () => {
    fetchMock.mockResolvedValue({ success: false, message: "The rubro \"Alimentos\" has accounts.", data: null });
    expect(await setRubroArchivedAction(ID, true)).toEqual({ status: "error", message: "The rubro \"Alimentos\" has accounts.", errors: {} });
    expect(revalidateTag).not.toHaveBeenCalled();
  });

  it("renames and moves an account", async () => {
    await updateAccountAction(idle, form({ id: ID, name: "Carnicería", groupId: OTHER }));
    expect(fetchMock).toHaveBeenCalledWith(`/account/${ID}`, {
      method: "PUT",
      auth: true,
      body: JSON.stringify({ name: "Carnicería", groupId: OTHER }),
    });
  });

  it.each([
    ["create without name", () => createRubroAction(idle, form({ name: "", nature: "4" }))],
    ["create without nature", () => createRubroAction(idle, form({ name: "Alimentos" }))],
    ["rename a non-uuid id", () => renameRubroAction(idle, form({ id: "../oauth", name: "x" }))],
    ["merge without target", () => mergeRubroAction(idle, form({ id: ID }))],
    ["delete a non-uuid id", () => deleteRubroAction(idle, form({ id: "1?x=y" }))],
    ["update without rubro", () => updateAccountAction(idle, form({ id: ID, name: "Caja" }))],
    ["archive a non-uuid id", () => setRubroArchivedAction("../oauth", true)],
  ])("rejects %s without calling the API", async (_, run) => {
    expect((await run()).status).toBe("error");
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("returns the API message and doesn't refresh when the API rejects the change", async () => {
    fetchMock.mockResolvedValue({ success: false, message: "Cannot delete a rubro that has accounts.", data: null });

    expect(await deleteRubroAction(idle, form({ id: ID }))).toEqual({
      status: "error",
      message: "Cannot delete a rubro that has accounts.",
      errors: {},
    });
    expect(revalidateTag).not.toHaveBeenCalled();
  });

  it("returns a connection error when the request throws", async () => {
    fetchMock.mockRejectedValue(new Error("boom"));
    expect(await renameRubroAction(idle, form({ id: ID, name: "x" }))).toEqual({ status: "error", message: "Error de conexión", errors: {} });
  });

  it("marks a rubro as cash and refreshes the cash flow", async () => {
    await setRubroCashAction(ID, true);
    expect(fetchMock).toHaveBeenCalledWith(`/account-group/${ID}/cash`, { method: "PUT", auth: true, body: JSON.stringify({ isCash: true }) });
    expect(revalidateTag).toHaveBeenCalledWith("cashflow", {});
    expect((await setRubroCashAction("x", true)).status).toBe("error");
  });
});
