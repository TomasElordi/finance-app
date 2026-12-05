import { ActionState } from "@/src/shared/types/action-state";

type CreateAccountErrors = Partial<Record<"name" | "nature" | "group" | "newGroupName", string>>;

export type CreateAccountActionState = ActionState<CreateAccountErrors>;
