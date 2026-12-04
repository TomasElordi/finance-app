# Frontend

Next.js 16 (App Router, Server Components y server actions), Tailwind y shadcn/ui. Todo lo que habla con la API corre en el servidor: el navegador nunca ve el access token ni la URL de la API.

## Requisitos

- Node.js 20.9 o superior (lo que pide Next 16) y npm.
- La API corriendo en local. Cómo levantarla (Postgres en Docker, `.env.local`, migraciones) está en [docs/local-dev.md](../docs/local-dev.md).

## Variables de entorno

Creá `frontend/.env.development` (git lo ignora):

```
API_URL=http://localhost:5082
```

| Variable | Obligatoria | Para qué |
| --- | --- | --- |
| `API_URL` | Sí | URL base de la API. Solo se usa del lado del servidor. |
| `ACCESS_TOKEN_MAX_AGE` | No | Duración en segundos de la cookie de sesión. Por defecto, 86400 (24 h). |
| `CLIENT_IP_FORWARD_SECRET` | No | El mismo valor que `ClientIp:ForwardSecret` de la API (secret `CLIENT_IP_FORWARD_SECRET` en GitHub). Con él, el login y el registro le pasan a la API la IP del visitante y los límites por IP se aplican a cada visitante. Solo hex (`openssl rand -hex 32`). Cargalo en Vercel antes que en GitHub. |

## Correr en local

```bash
cd frontend
npm install
npm run dev
```

La app queda en [http://localhost:3000](http://localhost:3000). No hay datos de prueba: registrate desde la app y cargá cuentas y asientos desde la UI.

## Antes de abrir un PR

```bash
npm run lint
npx tsc --noEmit
npm run test        # Vitest
```

## Estructura

- `app/`: rutas. Cada `page.tsx` solo compone: lee datos y renderiza la vista de la feature.
- `src/features/<feature>/`: `actions/`, `components/`, `data/`, `types/` y `utils/` de cada feature.
- `src/shared/`: lo que usan dos o más features (`components/ui` es shadcn).
- `proxy.ts`: el proxy de Next que protege las rutas autenticadas.

Las convenciones completas (lecturas cacheadas, server actions, componentes) están en [docs/frontend.md](../docs/frontend.md).

## Deploy

El frontend se despliega en Vercel.
