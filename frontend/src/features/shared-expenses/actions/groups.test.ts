import { describe, expect, it, vi } from "vitest";

vi.mock("@/src/shared/lib/api", () => ({ serverFetch: vi.fn() }));
vi.mock("next/cache", () => ({ revalidateTag: vi.fn(), refresh: vi.fn() }));

import { serverFetch } from "@/src/shared/lib/api";
import {
  createGroupAction,
  joinGroupAction,
  leaveGroupAction,
  regenerateInviteCodeAction,
  removeMemberAction,
  renameGroupAction,
} from "./groups";

const fetchMock = vi.mocked(serverFetch);
const G = "3f2b8c1e-9a4d-4e6f-8b7a-1c2d3e4f5a6b";
const M = "9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b";

describe("shared group actions", () => {
  it.each([
    ["createGroupAction", () => createGroupAction("Casa"), "/shared-groups", "POST", { name: "Casa" }],
    ["joinGroupAction", () => joinGroupAction("ABC123"), "/shared-groups/join", "POST", { code: "ABC123" }],
    ["renameGroupAction", () => renameGroupAction(G, "Depto"), `/shared-groups/${G}`, "PUT", { name: "Depto" }],
    ["regenerateInviteCodeAction", () => regenerateInviteCodeAction(G), `/shared-groups/${G}/invite-code`, "POST", undefined],
    ["leaveGroupAction", () => leaveGroupAction(G), `/shared-groups/${G}/members/me`, "DELETE", undefined],
    ["removeMemberAction", () => removeMemberAction(G, M), `/shared-groups/${G}/members/${M}`, "DELETE", undefined],
  ] as const)("%s calls %s with %s", async (_name, run, path, method, body) => {
    fetchMock.mockResolvedValue({ success: true, message: "", data: { id: G } });

    expect((await run()).status).toBe("success");
    const [calledPath, init] = fetchMock.mock.calls[0];
    expect(calledPath).toBe(path);
    expect(init).toMatchObject({ method, auth: true });
    expect(init?.body === undefined ? undefined : JSON.parse(init.body as string)).toEqual(body);
  });

  it("returns { status: 'error' } when the API fails", async () => {
    fetchMock.mockResolvedValue({ success: false, message: "No sos miembro", data: null });
    expect(await leaveGroupAction(G)).toEqual({ status: "error", message: "No sos miembro" });
  });

  it.each([
    ["renameGroupAction", () => renameGroupAction("../join", "x")],
    ["regenerateInviteCodeAction", () => regenerateInviteCodeAction("x?y")],
    ["leaveGroupAction", () => leaveGroupAction("")],
    ["removeMemberAction (group)", () => removeMemberAction("../join", M)],
    ["removeMemberAction (member)", () => removeMemberAction(G, "me/../..")],
    ["removeMemberAction (me)", () => removeMemberAction(G, "me")],
  ])("%s never calls the API with an unsafe group id", async (_name, run) => {
    await run().catch(() => undefined);
    expect(fetchMock).not.toHaveBeenCalled();
  });

  // apiPath is evaluated before runSharedRequest's try/catch, so a bad id throws
  // out of the server action instead of returning { status: "error" }.
  it("returns { status: 'error' } instead of throwing for an unsafe group id", async () => {
    await expect(leaveGroupAction("../join")).resolves.toMatchObject({ status: "error" });
  });
});
