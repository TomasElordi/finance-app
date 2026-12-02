import { describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({ serverFetch: vi.fn() }));
vi.mock("next/cache", () => ({ revalidateTag: vi.fn() }));

import { revalidateTag } from "next/cache";
import { serverFetch } from "@/src/shared/lib/api";
import { createPersonAction } from "./create-person";

const fetchMock = vi.mocked(serverFetch);

describe("createPersonAction", () => {
  it("creates the person and returns it", async () => {
    const person = { id: "p1", name: "Juan" };
    fetchMock.mockResolvedValue({ success: true, message: "", data: person });

    expect(await createPersonAction("Juan")).toEqual({ status: "success", person });
    expect(fetchMock).toHaveBeenCalledWith("/card/people", {
      method: "POST",
      auth: true,
      body: JSON.stringify({ name: "Juan" }),
    });
    expect(revalidateTag).toHaveBeenCalledWith("people", {});
  });

  it("returns the API message on failure", async () => {
    fetchMock.mockResolvedValue({ success: false, message: "Duplicada", data: null });
    expect(await createPersonAction("Juan")).toEqual({ status: "error", message: "Duplicada" });
    expect(revalidateTag).not.toHaveBeenCalled();
  });

  it("returns a default message for an empty response", async () => {
    fetchMock.mockResolvedValue(null);
    expect(await createPersonAction("Juan")).toEqual({ status: "error", message: "Error al crear la persona" });
  });

  it("returns a connection error when the request throws", async () => {
    fetchMock.mockRejectedValue(new Error("down"));
    expect(await createPersonAction("Juan")).toEqual({ status: "error", message: "Error de conexión" });
  });
});
