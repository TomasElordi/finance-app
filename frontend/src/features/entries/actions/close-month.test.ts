import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({ serverFetch: vi.fn() }));
vi.mock("next/cache", () => ({ revalidateTag: vi.fn(), refresh: vi.fn() }));

import { refresh, revalidateTag } from "next/cache";
import { serverFetch } from "@/src/shared/lib/api";
import { closeMonthAction } from "./close-month";

const fetchMock = vi.mocked(serverFetch);
const idle = { status: "idle" } as const;

beforeEach(() => {
  vi.spyOn(console, "log").mockImplementation(() => {});
});

describe("closeMonthAction", () => {
  it("posts to the close-month endpoint and refreshes dependents", async () => {
    fetchMock.mockResolvedValue({ success: true, message: "", data: {} });

    expect(await closeMonthAction(idle, new FormData())).toEqual({ status: "success" });
    expect(fetchMock).toHaveBeenCalledWith("/entry/close-month", { method: "POST", auth: true });
    expect(revalidateTag).toHaveBeenCalledWith("reports", {});
    expect(refresh).toHaveBeenCalled();
  });

  it("returns the API message on failure", async () => {
    fetchMock.mockResolvedValue({ success: false, message: "Ya cerrado", data: null });
    expect(await closeMonthAction(idle, new FormData())).toEqual({ status: "error", message: "Ya cerrado", errors: {} });
    expect(refresh).not.toHaveBeenCalled();
  });

  it("returns a connection error when the request throws", async () => {
    fetchMock.mockRejectedValue(new Error("down"));
    expect(await closeMonthAction(idle, new FormData())).toEqual({
      status: "error",
      message: "Error de conexión",
      errors: {},
    });
  });
});
