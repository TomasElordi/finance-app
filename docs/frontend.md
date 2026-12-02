# Guía de frontend (`frontend/`)

Next.js 16 con App Router. Todo lo que habla con la API corre en el servidor: el navegador nunca ve el access token ni la URL de la API.

## Estructura de una feature

```
src/features/<feature>/
  actions/     server actions ("use server"): un archivo por acción
  components/  componentes de la feature (*-view, *-section, *-sheet, *-skeleton)
  data/        lecturas cacheadas ("use cache") para Server Components
  types/       tipos de la API, schemas zod y estados de las acciones
  utils/       funciones puras (formato, cálculos), con su *.test.ts al lado
```

- `app/(app)/<ruta>/page.tsx` solo compone: llama a `data/` y renderiza la vista de la feature.
- Lo que usan dos o más features va en `src/shared/` (`components/ui` es shadcn: no lo edites salvo que haga falta).
- No crees carpetas vacías ni helpers sin usar.

## Lecturas (`data/`)

```ts
async function fetchAccounts(token: string): Promise<Account[]> {
  "use cache";
  cacheTag("accounts");
  return (await fetchApiData<{ accounts: Account[] }>("/account", token)).accounts;
}

export async function getAccounts() {
  const token = await session.getAccessToken();
  if (!token) return [];
  return fetchAccounts(token);
}
```

- Siempre `fetchApiData`: etiqueta el cache con la sesión (el logout lo invalida) y lanza un error ante una falla, para que el error no quede cacheado como "sin datos".
- Una etiqueta (`cacheTag`) por recurso, para poder invalidarla desde las acciones.

## Escrituras (`actions/`)

1. Validá la entrada con el schema zod de `types/`, aunque el form ya valide: los argumentos de una server action llegan del cliente sin garantías.
2. Armá las URLs con parámetros usando `` apiPath`/entry/${id}` ``, nunca con interpolación directa.
3. Llamá a `serverFetch` y devolvé un estado tipado (`{ status: "success" }` o `{ status: "error", message }`). No lances errores hacia el cliente.
4. Si la acción salió bien, `revalidateTag("<recurso>", {})`.
5. Nunca loguees datos del usuario ni credenciales. Nada de `console.log(error)` con el request.

## Componentes

- Server Components por defecto. Usá `"use client"` solo donde hay estado, eventos o efectos.
- Los estados de carga van como `*-skeleton.tsx`, dentro de un `<Suspense>`.
- Formato de montos, fechas y porcentajes en `utils/` (testeable), no inline en el JSX.
- Campos sensibles (contraseñas de terceros): limpialos después de enviar y no los guardes en `localStorage` ni en la URL.

## Calidad

```bash
npm run lint
npx tsc --noEmit
npm run test        # Vitest
```

Toda función en `utils/` o en `src/shared/lib/`, todo schema y toda acción con lógica lleva tests (ver `docs/testing.md`).
