"use client";

import { useActionState, useState, useTransition } from "react";
import { deleteEntryAction } from "@/src/features/entries/actions/delete-entry";
import { Button } from "@/src/shared/components/ui/button";
import { Trash2 } from "lucide-react";
import { ActionState } from "@/src/shared/types/action-state";
import AlertConfirm from "@/src/shared/components/alert-confirm";

const initialState: ActionState = { status: "idle" };

export default function DeleteEntryForm({ id, isClosing = false }: { id: string; isClosing?: boolean }) {
  const [state, formAction, pending] = useActionState(
    deleteEntryAction,
    initialState,
  );
  const [isPending, startTransition] = useTransition();
  const [alertConfirmOpen, setAlertConfirmOpen] = useState(false);
  const [payload, setPayload] = useState<FormData>();
  const handleDelete = (payload: FormData) => {
    setPayload(payload);
    setAlertConfirmOpen(true);
  };
  const onAlertConfirm = () => {
    if (!payload) return;
    startTransition(() => formAction(payload));
    setAlertConfirmOpen(false);
  };
  const onAlertCancel = () => {
    setAlertConfirmOpen(false);
  };
  return (
    <>
      <AlertConfirm
        title={isClosing ? "¿Reabrir el mes?" : "¿Estás seguro que quieres eliminar este asiento contable?"}
        description={
          isClosing
            ? "Se borra el asiento de cierre y los saldos de Resultado vuelven a como estaban. Solo se puede borrar el último cierre."
            : "Esta acción no se puede deshacer."
        }
        open={alertConfirmOpen}
        onConfirm={onAlertConfirm}
        onCancel={onAlertCancel}
      />
      <form action={handleDelete}>
        <input type="hidden" name="id" value={id} />
        <Button
          type="submit"
          variant="ghost"
          size="icon-sm"
          disabled={pending || isPending}
          aria-label={isClosing ? "Borrar cierre" : "Eliminar asiento"}
        >
          <Trash2 className="h-4 w-4 text-destructive" />
        </Button>
        {state.status === "error" && (
          <p className="text-xs text-destructive mt-1">{state.message}</p>
        )}
      </form>
    </>
  );
}
