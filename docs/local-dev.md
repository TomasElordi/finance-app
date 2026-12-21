# Desarrollo local

El desarrollo local usa un Postgres en Docker, nunca la base de producción (Supabase).

## 1. Base de datos

La primera vez, creá el contenedor (elegí vos la contraseña):

```bash
docker run -d --name finance-local-pg -e POSTGRES_DB=finance -e POSTGRES_PASSWORD=<una-contraseña-local> -p 55432:5432 -v finance-local-pg:/var/lib/postgresql/data postgres:16
```

Las veces siguientes alcanza con:

```bash
docker start finance-local-pg
```

Usuario `postgres` (el default de la imagen), base `finance`, puerto `55432` en tu máquina. Los datos viven en el volumen `finance-local-pg`, así que sobreviven a reinicios del contenedor.

Las migraciones crean policies de RLS para el rol `finance_app`, así que ese rol tiene que existir antes de migrar una base nueva:

```bash
docker exec -i finance-local-pg psql -U postgres -d finance < api/Database/app-role.sql
```

Con el usuario `postgres` (superusuario) la API local saltea RLS. Para probarla como en producción, conectala como `finance_app` (`\password finance_app` en `psql` y esas credenciales en `.env.local`).

## 2. `.env.local`

```bash
cp .env.example .env.local
```

Si también tenés variables de producción, guardalas en otro archivo (por ejemplo `.env.prod`). Git ignora todos los `.env*` salvo `.env.example`.

Completá `POSTGRES_PASSWORD` y `Jwt__Key` (`openssl rand -base64 48`). El password es el que se usó en el `docker run`. Si no lo sabés, consultalo en el contenedor:

```bash
docker inspect finance-local-pg --format '{{range .Config.Env}}{{println .}}{{end}}' | grep POSTGRES_PASSWORD
```

Si la API falla con `28P01: password authentication failed`, es este valor. `POSTGRES_SSL_MODE=Disable` es obligatorio en local: sin esa variable la API exige SSL verificado contra el certificado de Supabase.

Si tenés un `api/appsettings.Development.json`, revisá que no tenga credenciales de producción. La API no lee `ConnectionStrings` de ahí (la conexión se arma solo con las variables `POSTGRES_*`), pero sí lee `Jwt:*` cuando no hay variable de entorno.

## 3. API

La API no carga ningún archivo `.env` por su cuenta: exportalo en la shell antes de correrla.

```bash
set -a && source .env.local && set +a && dotnet run --project api --launch-profile http
```

Queda en `http://localhost:5082` (Scalar en `/scalar`). Al arrancar aplica todas las migraciones pendientes, así que una base vacía queda con el esquema completo.

## 4. Frontend

En `frontend/.env.development`:

```
API_URL=http://localhost:5082
```

```bash
cd frontend && npm install && npm run dev
```

## 5. Datos de prueba

No hay seed: las migraciones crean el esquema vacío. Registrate desde la app en `http://localhost:3000` o con:

```bash
curl -s http://localhost:5082/api/auth/register -H 'Content-Type: application/json' -d '{"name":"Dev","email":"dev@example.test","password":"<contraseña-de-prueba>"}'
```

y cargá cuentas, asientos y presupuestos desde la UI (o desde Claude vía `/mcp`). No copies datos de producción a local.

Para empezar de cero:

```bash
docker exec finance-local-pg dropdb -U postgres --force finance
```

```bash
docker exec finance-local-pg createdb -U postgres finance
```

y volvé a levantar la API.

## Comprobar a qué base apunta la API

```bash
docker exec finance-local-pg psql -U postgres -d finance -c 'select count(*) from "__EFMigrationsHistory";'
```

Si devuelve filas después de arrancar la API, está usando la base local.
