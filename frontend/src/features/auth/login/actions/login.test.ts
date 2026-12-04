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
import { loginAction } from "./login";

const fetchMock = vi.mocked(serverFetch);
const idle = { status: "idle" } as const;
const PASSWORD = "s3cret-password";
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

const credentials = { email: "ana@example.com", password: PASSWORD };
let logSpy: ReturnType<typeof vi.spyOn>;

beforeEach(() => {
  logSpy = vi.spyOn(console, "log").mockImplementation(() => {});
});

describe("loginAction", () => {
  it("logs in without a session token, stores the session and redirects home", async () => {
    fetchMock.mockResolvedValue(authOk);

    await expect(loginAction(idle, form(credentials))).rejects.toThrow("NEXT_REDIRECT");

    expect(fetchMock).toHaveBeenCalledWith("/auth/login", {
      method: "POST",
      auth: false,
      forwardClientIp: true,
      body: JSON.stringify(credentials),
    });
    expect(session.setAccessToken).toHaveBeenCalledWith("tok");
    expect(session.setUserName).toHaveBeenCalledWith("Ana");
    expect(redirect).toHaveBeenCalledWith("/home", "replace");
  });

  it("redirects to a safe next param", async () => {
    fetchMock.mockResolvedValue(authOk);
    await expect(loginAction(idle, form({ ...credentials, next: "/shared-expenses?join=X" }))).rejects.toThrow();
    expect(redirect).toHaveBeenCalledWith("/shared-expenses?join=X", "replace");
  });

  it("ignores an external next param", async () => {
    fetchMock.mockResolvedValue(authOk);
    await expect(loginAction(idle, form({ ...credentials, next: "//evil.com" }))).rejects.toThrow();
    expect(redirect).toHaveBeenCalledWith("/home", "replace");
  });

  it("returns field errors without calling the API for invalid input", async () => {
    const result = await loginAction(idle, form({ email: "nope", password: "123" }));
    expect(result).toEqual({
      status: "error",
      message: "Invalid credencials.",
      errors: {
        email: "Invalid email.",
        password: "The password must have a minimum of 6 characters.",
      },
    });
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("returns the API message for wrong credentials and keeps no session", async () => {
    fetchMock.mockResolvedValue({ success: false, message: "Credenciales inválidas", data: null });
    expect(await loginAction(idle, form(credentials))).toEqual({
      status: "error",
      message: "Credenciales inválidas",
      errors: {},
    });
    expect(session.setAccessToken).not.toHaveBeenCalled();
    expect(redirect).not.toHaveBeenCalled();
  });

  it("returns a connection error when the API is down or answers with nothing", async () => {
    fetchMock.mockRejectedValueOnce(new Error("fetch failed"));
    expect(await loginAction(idle, form(credentials))).toMatchObject({ status: "error", message: "Error de conexión" });

    fetchMock.mockResolvedValueOnce(null);
    expect(await loginAction(idle, form(credentials))).toMatchObject({ status: "error", message: "Error de conexión" });
    expect(redirect).not.toHaveBeenCalled();
  });

  it("never logs the password", async () => {
    fetchMock.mockRejectedValue(new Error("fetch failed"));
    await loginAction(idle, form(credentials));
    expect(JSON.stringify(logSpy.mock.calls.map((args) => args.map(String)))).not.toContain(PASSWORD);
  });
});
