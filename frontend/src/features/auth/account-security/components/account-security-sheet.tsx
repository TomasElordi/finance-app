"use client";

import { useActionState, useState, useTransition } from "react";
import AlertConfirm from "@/src/shared/components/alert-confirm";
import { Button } from "@/src/shared/components/ui/button";
import { Input } from "@/src/shared/components/ui/input";
import {
  Field,
  FieldDescription,
  FieldLabel,
} from "@/src/shared/components/ui/field";
import {
  Sheet,
  SheetContent,
  SheetDescription,
  SheetHeader,
  SheetTitle,
} from "@/src/shared/components/ui/sheet";
import { changePasswordAction } from "../actions/change-password";
import { revokeSessionsAction } from "../actions/revoke-sessions";
import { ChangePasswordActionState } from "../types/change-password-schema";

const initialState: ChangePasswordActionState = { status: "idle" };

const PASSWORD_FIELDS = [
  { name: "currentPassword", label: "Contraseña actual", autoComplete: "current-password" },
  { name: "newPassword", label: "Contraseña nueva", autoComplete: "new-password" },
  { name: "confirmPassword", label: "Repetí la contraseña nueva", autoComplete: "new-password" },
] as const;

export function AccountSecuritySheet({
  open,
  onOpenChange,
}: {
  open: boolean;
  onOpenChange: (open: boolean) => void;
}) {
  const [state, formAction, changing] = useActionState(changePasswordAction, initialState);
  const [confirmRevoke, setConfirmRevoke] = useState(false);
  const [revoking, startRevoke] = useTransition();
  const [revokeError, setRevokeError] = useState<string | null>(null);

  function revoke() {
    setConfirmRevoke(false);
    setRevokeError(null);
    startRevoke(async () => {
      // On success the action redirects to the login.
      const result = await revokeSessionsAction();
      setRevokeError(result.message);
    });
  }

  return (
    <Sheet open={open} onOpenChange={onOpenChange}>
      <SheetContent className="overflow-y-auto sm:max-w-md">
        <SheetHeader>
          <SheetTitle>Seguridad</SheetTitle>
          <SheetDescription>
            Cambiá tu contraseña o cerrá la sesión en todos tus dispositivos.
          </SheetDescription>
        </SheetHeader>

        <div className="flex flex-col gap-5 p-4">
          <section className="flex flex-col gap-3">
            <h3 className="text-sm font-medium">Cambiar contraseña</h3>
            <form action={formAction} className="flex flex-col gap-4">
              {PASSWORD_FIELDS.map((field) => {
                const error = state.status === "error" ? state.errors[field.name] : undefined;
                return (
                  <Field key={field.name} className="grid gap-2" data-invalid={!!error}>
                    <FieldLabel htmlFor={field.name}>{field.label}</FieldLabel>
                    <Input
                      id={field.name}
                      name={field.name}
                      type="password"
                      autoComplete={field.autoComplete}
                      aria-invalid={!!error}
                      required
                    />
                    {error && (
                      <FieldDescription className="text-sm text-destructive">{error}</FieldDescription>
                    )}
                  </Field>
                );
              })}
              <p className="text-sm text-muted-foreground">
                Al cambiarla se cierran todas tus sesiones, incluida esta, y se
                desconectan los clientes MCP. Después ingresás con la nueva.
              </p>
              {state.status === "error" && (
                <p className="text-sm text-destructive">{state.message}</p>
              )}
              <Button type="submit" className="self-start" disabled={changing}>
                {changing ? "Cambiando…" : "Cambiar contraseña"}
              </Button>
            </form>
          </section>

          <section className="flex flex-col gap-2 border-t pt-4">
            <h3 className="text-sm font-medium">Cerrar todas las sesiones</h3>
            <p className="text-sm text-muted-foreground">
              Cierra la sesión en todos los navegadores y dispositivos, incluido
              este. Los clientes MCP se desconectan aparte, desde “Conectar MCP”.
            </p>
            <Button
              variant="outline"
              className="self-start"
              disabled={revoking}
              onClick={() => setConfirmRevoke(true)}
            >
              {revoking ? "Cerrando…" : "Cerrar todas las sesiones"}
            </Button>
            {revokeError && <p className="text-sm text-destructive">{revokeError}</p>}
          </section>
        </div>
      </SheetContent>
      <AlertConfirm
        open={confirmRevoke}
        title="¿Cerrar todas las sesiones?"
        description="Vas a tener que volver a ingresar en todos tus dispositivos, también en este."
        confirmText="Cerrar sesiones"
        onCancel={() => setConfirmRevoke(false)}
        onConfirm={revoke}
      />
    </Sheet>
  );
}
