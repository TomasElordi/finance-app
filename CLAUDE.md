# finance-app

App de finanzas personales: contabilidad por partida doble, presupuestos, tarjetas, gastos compartidos e inversiones. También expone un servidor MCP (con OAuth) para usarla desde Claude.

- `api/`: ASP.NET Core (.NET 10) en AWS Lambda (SAM). EF Core + Postgres (Supabase).
- `frontend/`: Next.js 16 (App Router, Server Components, server actions), Tailwind y shadcn/ui.
- `tests/api.Tests/`: xUnit. `Unit/` tiene la lógica pura. `Integration/` levanta la API en memoria contra un Postgres en Docker.

**El repo es público.** Nunca commitees secretos, `.env`, `appsettings.Development.json` ni informes de seguridad (`security-review-*.md`).

## Comandos

```bash
dotnet build api
dotnet test tests/api.Tests          # necesita Docker corriendo (usa la imagen postgres:17)
cd frontend && npm run lint && npm run test && npx tsc --noEmit
cd api && dotnet ef migrations add <Nombre>
```

Un push a `main` que toque `api/**` o `tests/**` despliega a producción (`.github/workflows/deploy.yml`) y aplica las migraciones en el workflow, antes de subir el código. Trabajá siempre en una rama.

## Reglas que hay que respetar

Los detalles y ejemplos de cada regla están en `docs/`:
[backend](docs/backend.md), [frontend](docs/frontend.md), [testing](docs/testing.md), [seguridad](docs/security.md).

1. **Controllers finos.** Heredan de `ApiControllerBase`, usan `UserId`, llaman a un service y devuelven `ApiResponse<T>`. Sin try/catch: los errores los maneja `ApiExceptionFilter`.
2. **Las reglas de negocio y las validaciones van en el service**, no en el controller ni en el tool MCP. REST y MCP tienen que aplicar exactamente las mismas reglas.
3. **Los errores de dominio se lanzan como excepción** (`ValidationException`, `NotFoundException`, `ConflictException`…). Nunca devuelvas un 500 por un error del usuario.
4. **Toda consulta filtra por `UserId`** (o por membresía, en los grupos compartidos). Un recurso de otro usuario se trata como inexistente: devuelve 404, no 403.
5. **Montos:** usá `Money.EnsureWithinLimit` en todo número que ingrese el usuario, y `Period.Validate` en todo par año/mes.
6. **Todo cambio de comportamiento lleva tests**: el caso feliz, las validaciones, los límites y el aislamiento entre usuarios. Ver la checklist en `docs/testing.md`.
7. **Nada sensible en logs ni en respuestas:** ni contraseñas, ni tokens, ni emails completos, ni detalles internos en un 500.
