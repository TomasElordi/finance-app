"use client";

import { useActionState, useState, useTransition } from "react";
import { Trash2 } from "lucide-react";
import { deleteRubroAction } from "@/src/features/accounts/actions/rubro-actions";
import { Button } from "@/src/shared/components/ui/button";
import { ActionState } from "@/src/shared/types/action-state";
import AlertConfirm from "@/src/shared/components/alert-confirm";

const initialState: ActionState = { status: "idle" };

// Only an empty rubro can be deleted: one with accounts is merged or emptied first.
export default function DeleteRubroForm({ id, name }: { id: string; name: string }) {
  const [state, formAction, pending] = useActionState(deleteRubroAction, initialState);
  const [isPending, startTransition] = useTransition();
  const [confirmOpen, setConfirmOpen] = useState(false);

  const onConfirm = () => {
    const payload = new FormData();
    payload.set("id", id);
    startTransition(() => formAction(payload));
    setConfirmOpen(false);
  };

  return (
    <>
      <AlertConfirm
        title={`¿Eliminar el rubro ${name}?`}
        description="Solo se puede eliminar un rubro sin cuentas ni presupuestos."
        open={confirmOpen}
        onConfirm={onConfirm}
        onCancel={() => setConfirmOpen(false)}
      />
      <Button
        type="button"
        variant="ghost"
        size="icon-sm"
        disabled={pending || isPending}
        aria-label={`Eliminar el rubro ${name}`}
        onClick={() => setConfirmOpen(true)}
      >
        <Trash2 className="h-4 w-4 text-destructive" />
      </Button>
      {state.status === "error" && <p className="text-xs text-destructive">{state.message}</p>}
    </>
  );
}
