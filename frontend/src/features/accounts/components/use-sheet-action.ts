"use client";

import { useActionState, useState } from "react";
import { ActionState } from "@/src/shared/types/action-state";

const idle: ActionState = { status: "idle" };

// A form action inside a sheet: the sheet closes when the action succeeds.
export function useSheetAction(action: (prev: ActionState, formData: FormData) => Promise<ActionState>) {
  const [open, setOpen] = useState(false);
  const [state, formAction, pending] = useActionState(action, idle);

  // React to a new action result while rendering (instead of setState in an effect):
  // https://react.dev/learn/you-might-not-need-an-effect#adjusting-some-state-when-a-prop-changes
  const [handledState, setHandledState] = useState(state);
  if (state !== handledState) {
    setHandledState(state);
    if (state.status === "success") setOpen(false);
  }

  const error = state.status === "error" ? state.message : undefined;
  return { open, setOpen, formAction, pending, error };
}
