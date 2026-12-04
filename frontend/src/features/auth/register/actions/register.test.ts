import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({ serverFetch: vi.fn() }));
vi.mock("@/src/shared/lib/session", () => ({
  session: { setAccessToken: vi.fn(), setUserName: vi.fn() },
}));
vi.mock("next/navigation", () => ({
  RedirectType: { push: "push", replace: "replace" },
  redirect: vi.fn(() => {
    throw new Error("NEXT_REDIRECT");
  }),
}));

import { redirect } from "next/navigation";
import { serverFetch } from "@/src/shared/lib/api";
import { session } from "@/src/shared/lib/session";
import { registerAction } from "./register";

const fetchMock = vi.mocked(serverFetch);
const idle = { status: "idle" } as const;
const valid = { name: "Ana", email: "ana@example.com", password: "secret1", confirm_password: "secret1" };
const authOk = {
  success: true,
  message: "",
  data: { accessToken: "tok", user: { id: "u1", name: "Ana", email: "ana@example.com" } },
};

function form(values: Record<string, string>) {
  const data = new FormData();
  for (const [k, v] of Object.entries(values)) data.append(k, v);
  return data;
}

beforeEach(() => {
  vi.spyOn(console, "log").mockImplementation(() => {});
});

describe("registerAction", () => {
  it("registers, stores the session like login does and redirects", async () => {
    fetchMock.mockResolvedValue(authOk);

    await expect(registerAction(idle, form({ ...valid, next: "/budget" }))).rejects.toThrow("NEXT_REDIRECT");

    expect(fetchMock).toHaveBeenCalledWith("/auth/register", {
      method: "POST",
      auth: false,
      forwardClientIp: true,
      body: JSON.stringify(valid),
    });
    expect(session.setAccessToken).toHaveBeenCalledWith("tok");
    expect(session.setUserName).toHaveBeenCalledWith("Ana");
    expect(redirect).toHaveBeenCalledWith("/budget", "replace");
  });

  it("returns field errors for invalid input", async () => {
    const result = await registerAction(idle, form({ name: "A", email: "x", password: "1", confirm_password: "1" }));
    expect(result).toMatchObject({
      status: "error",
      errors: {
        name: "The name must have a minimum of 3 characters.",
        email: "Invalid email.",
        password: "The password must have a minimum of 6 characters.",
      },
    });
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("rejects mismatched passwords before calling the API", async () => {
    const result = await registerAction(idle, form({ ...valid, confirm_password: "secret2" }));
    expect(result).toEqual({
      status: "error",
      message: "Password and confirm password must be equals.",
      errors: {},
    });
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("returns the API message when registration fails", async () => {
    fetchMock.mockResolvedValue({ success: false, message: "Email en uso", data: null });
    expect(await registerAction(idle, form(valid))).toEqual({ status: "error", message: "Email en uso", errors: {} });
    expect(session.setAccessToken).not.toHaveBeenCalled();
    expect(redirect).not.toHaveBeenCalled();
  });

  it("returns a connection error when the request throws", async () => {
    fetchMock.mockRejectedValue(new Error("down"));
    expect(await registerAction(idle, form(valid))).toEqual({
      status: "error",
      message: "Error de conexión",
      errors: {},
    });
  });
});
