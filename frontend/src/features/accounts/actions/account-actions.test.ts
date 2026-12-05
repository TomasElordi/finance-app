import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({ serverFetch: vi.fn() }));
vi.mock("next/cache", () => ({ revalidateTag: vi.fn(), refresh: vi.fn() }));

import { refresh, revalidateTag } from "next/cache";
import { serverFetch } from "@/src/shared/lib/api";
import { archiveAccount, unarchiveAccount } from "./account-actions";

const fetchMock = vi.mocked(serverFetch);
const ID = "3f2b8c1e-9a4d-4e6f-8b7a-1c2d3e4f5a6b";

beforeEach(() => {
  vi.resetAllMocks();
  fetchMock.mockResolvedValue({ success: true, message: "", data: {} });
});

describe("account actions", () => {
  it("archives an account and refreshes accounts, budgets and reports", async () => {
    expect(await archiveAccount(ID)).toEqual({ status: "success" });
    expect(fetchMock).toHaveBeenCalledWith(`/account/${ID}/archive`, { method: "POST", auth: true });
    for (const tag of ["accounts", "budgets", "budget-summary", "reports"]) expect(revalidateTag).toHaveBeenCalledWith(tag, {});
    expect(refresh).toHaveBeenCalled();
  });

  it("unarchives an account", async () => {
    expect(await unarchiveAccount(ID)).toEqual({ status: "success" });
    expect(fetchMock).toHaveBeenCalledWith(`/account/${ID}/unarchive`, { method: "POST", auth: true });
  });

  it("returns the API's error, such as a balance that isn't zero", async () => {
    fetchMock.mockResolvedValue({ success: false, message: "The account \"Caja\" has a balance.", data: null });

    expect(await archiveAccount(ID)).toEqual({ status: "error", message: "The account \"Caja\" has a balance.", errors: {} });
    expect(refresh).not.toHaveBeenCalled();
  });

  it("rejects an invalid id without calling the API", async () => {
    expect(await archiveAccount("../entry")).toMatchObject({ status: "error" });
    expect(await unarchiveAccount("x")).toMatchObject({ status: "error" });
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("reports a connection error", async () => {
    fetchMock.mockRejectedValue(new Error("offline"));

    expect(await unarchiveAccount(ID)).toMatchObject({ status: "error", message: "Error de conexión" });
  });
});
