"use server";

import { apiPath } from "@/src/shared/lib/api-path";
import { ActionResult, SharedGroupDetail } from "../types/shared";
import { runSharedRequest } from "./run";

export async function createGroupAction(name: string): Promise<ActionResult<SharedGroupDetail>> {
  return runSharedRequest<SharedGroupDetail>("", "POST", { name });
}

export async function joinGroupAction(code: string): Promise<ActionResult<SharedGroupDetail>> {
  return runSharedRequest<SharedGroupDetail>("/join", "POST", { code });
}

export async function renameGroupAction(groupId: string, name: string): Promise<ActionResult<SharedGroupDetail>> {
  return runSharedRequest<SharedGroupDetail>(() => apiPath`/${groupId}`, "PUT", { name });
}

export async function regenerateInviteCodeAction(groupId: string): Promise<ActionResult<SharedGroupDetail>> {
  return runSharedRequest<SharedGroupDetail>(() => apiPath`/${groupId}/invite-code`, "POST");
}

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

// The member must be a user id: "members/me" is the leave endpoint, so anything else
// would end up removing the caller instead.
export async function removeMemberAction(groupId: string, memberUserId: string): Promise<ActionResult<SharedGroupDetail>> {
  return runSharedRequest<SharedGroupDetail>(() => {
    if (!UUID.test(memberUserId)) throw new Error("Invalid member id.");
    return apiPath`/${groupId}/members/${memberUserId}`;
  }, "DELETE");
}

export async function leaveGroupAction(groupId: string): Promise<ActionResult> {
  return runSharedRequest(() => apiPath`/${groupId}/members/me`, "DELETE");
}
