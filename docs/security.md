# Reglas de seguridad

El repo es público. Todo lo que se commitea queda en el historial para siempre.

## Secretos

- Nunca commitees `.env`, `appsettings.Development.json`, claves, connection strings ni tokens. Si alguno se filtra, **rotalo**: borrarlo del archivo no alcanza.
- En producción, los secretos de la app (`POSTGRES_APP_PASSWORD`, `JWT_KEY`) son secrets de GitHub. El deploy los escribe en SSM Parameter Store como `SecureString` (`/finance-app/...`) y la Lambda los lee al arrancar (`SSM_PARAMETER_PATH`). **Nunca** van en variables de entorno ni en parámetros de la plantilla. `appsettings.json` solo tiene placeholders vacíos.
- Para rotar un secreto: actualizarlo en GitHub y correr a mano el workflow **Deploy API** (`workflow_dispatch`). Cada deploy reinicia todas las instancias de la Lambda.
- CI/CD: el deploy entra a AWS con OIDC (sin claves de larga duración), con un rol que solo confía en `main` (`infra/github-deploy-roles.yaml`). Las actions van fijadas por SHA (Dependabot las actualiza) y cada workflow declara sus `permissions`.
- Los tests usan su propia DB (Docker) y su propia clave JWT. Ningún test puede depender del `.env` local.

## Base de datos

- La API se conecta como `finance_app` (`api/Database/app-role.sql`): `SELECT`/`INSERT`/`UPDATE`/`DELETE` sobre las tablas de `public`, sin DDL, sin `TRUNCATE` y sin acceso a `__EFMigrationsHistory`. Su contraseña es el secret `POSTGRES_APP_PASSWORD`.
- El rol dueño (`postgres`, secret `POSTGRES_PASSWORD`) solo lo usa el workflow de deploy para migrar. Nunca llega al Lambda.
- **RLS por usuario.** Cada tabla con datos de usuario tiene una policy `TO finance_app` (migración `AddRowLevelSecurityPolicies`): por `user_id`, por el padre (`entry_lines`, `investment_snapshot_groups`, `shared_expense_splits`) o por membresía en el grupo (`app_is_group_member`). La API setea `app.user_id` en cada conexión que abre (`UserContextConnectionInterceptor`), con el usuario autenticado del request o vacío si no hay: sin usuario, las policies no muestran nada. `finance_app` no tiene `BYPASSRLS`. Las tablas de autenticación y de rate limiting (`users`, `refresh_token`, `oauth_*`, `login_failures`, `revoked_tokens`, `rate_limit_counters`) tienen una policy abierta para `finance_app`, porque se usan antes de saber quién es el usuario. `anon` y `authenticated` de Supabase no tienen ninguna policy, así que su Data API sigue bloqueada.
- Lo que un usuario tiene que hacer sobre filas que todavía no ve (unirse a un grupo por código, chequear que un código de invitación no exista) va en funciones `SECURITY DEFINER` con `search_path` fijo, que solo puede ejecutar `finance_app` y que actúan sobre el usuario de la conexión, nunca sobre uno que llegue por parámetro.
- **Toda tabla nueva necesita su policy en la misma migración.** Sin policy queda cerrada para la API (`RowLevelSecurityTests.EveryTable_HasRlsEnabledAndAPolicy` lo exige). La regla de filtrar por `UserId` en el service sigue igual: RLS es una segunda barrera, no la reemplaza.
- Volver atrás en una emergencia: `ALTER ROLE finance_app BYPASSRLS;` en el SQL editor de Supabase (al instante, sin deploy).

## Autenticación y autorización

- Todo controller con datos de usuario lleva `[Authorize]`. Los endpoints anónimos (login, registro, OAuth, well-known) son excepciones explícitas.
- Los access tokens son JWT con `jti`, que se valida contra la tabla de revocados en cada request (`Program.cs`, `OnTokenValidated`). Los refresh tokens se guardan solo como hash SHA-256 y rotan en cada uso.
- Los access tokens web duran 15 minutos y los de MCP, 1 hora (`JwtService`). El proxy del frontend renueva el web con el refresh token, que vive en una cookie httpOnly, cuando le quedan menos de 5 minutos: en las páginas protegidas, en `/` y en login/registro. Si la API rechaza (401) un token que todavía no venció, las lecturas mandan a `/login?session=expired`, donde el proxy no confía en ese token y solo entra si el refresh funciona; las server actions reciben un error con el mensaje de sesión expirada.
- "Cerrar todas las sesiones" (`POST /api/auth/sessions/revoke`) y el cambio de contraseña (`POST /api/auth/password`) marcan `User.WebTokensRevokedAt`: se rechaza todo token web emitido hasta ese segundo y se borran los refresh tokens. El cambio de contraseña además desconecta los clientes MCP (`McpTokensRevokedAt`) y pide la contraseña actual con el mismo bloqueo por intentos que el login.
- **Toda consulta filtra por usuario o membresía.** Un id ajeno se responde como inexistente (404). Los ids que vienen en el body también se validan: una cuenta usada en un asiento, una persona en un card item, un miembro en un split.
- Login: el mismo mensaje para un email inexistente y para una contraseña incorrecta. Los fallos se cuentan por email **y dirección del cliente**: 5 en 15 minutos bloquean esa dirección para esa cuenta (no a su dueño desde otra), y 50 desde todas las direcciones juntas bloquean la cuenta. Un login correcto limpia solo los fallos de su propia dirección.
- Registro: un email ya usado responde con un mensaje genérico (`AuthService.RegistrationFailedMessage`), y después de 3 registros con emails ya usados desde una dirección en una hora, esa dirección no puede registrarse hasta que termine la hora.
- OAuth/MCP:
  - Las `redirect_uri` solo pueden apuntar a hosts permitidos (`OAuth:AllowedRedirectHosts`; por defecto claude.ai, claude.com, chatgpt.com y los tres hosts del relay OAuth de Gemini: `oauth-redirect`, `oauth-redirect-test` y `oauth-redirect-sandbox` en googleusercontent.com, comparados por host exacto) o a loopback. Se aceptan hasta 10 por cliente: Gemini registra 6.
  - PKCE es obligatorio.
  - Los codes son de un solo uso y duran 5 minutos.
  - Los clientes se pueden revocar desde la app.
  - Registro dinámico (`/oauth/register`): body de hasta 16 KB (`[MaxRequestBodySize]`, mira `Content-Length` porque bajo Lambda `[RequestSizeLimit]` no aplica), hasta 5 `redirect_uris` de hasta 2.048 caracteres, y el error no repite la URI rechazada. Al `client_name` se le sacan los caracteres de control y de formato antes de guardarlo o loguearlo.
  - `OAuthClient.LastUsedAt` se actualiza al emitir un code o tokens. Cada registro borra los clientes que nunca se usaron y tienen más de un día, y los que no se usan hace más de 90 días (la vida del refresh token); el borrado arrastra sus codes y tokens.
  - Los access tokens de OAuth tienen como audiencia el recurso MCP (`{OAuth:Issuer}/mcp`) y llevan `client_id`; los de la web, `Jwt:Audience` y sin `client_id`. `/mcp` solo acepta los primeros y la API REST solo los segundos (`TokenAudiences`, dos esquemas en `Program.cs`).
  - El parámetro `resource` (RFC 8707), si viene, tiene que ser el endpoint MCP; si no, `invalid_target`.
- Grupos compartidos: el código de invitación vence a los 7 días y se puede regenerar (el anterior deja de servir). Solo quien administra el grupo puede quitar miembros, y solo con saldo en cero; al quitar a alguien se regenera el código. `join` tiene rate limiting.

## Entrada del usuario

- Validá en el service: largo, rango, `Money.EnsureWithinLimit`, `Period.Validate` y tamaño de las colecciones.
- Los enums entran solo por nombre (`"Debit"`, nunca `1`): cada enum de `Models/Enums` lleva `[JsonConverter(typeof(StrictEnumConverter<T>))]` (un test lo exige) y el service valida `Enum.IsDefined`, porque las tools MCP arman los DTOs sin pasar por JSON.
- Los endpoints anónimos que crean filas o verifican contraseñas llevan `[EnableRateLimiting(...)]` (en memoria, por instancia) y `[DurableRateLimit(...)]` (en la tabla `rate_limit_counters`, igual para todas las instancias del Lambda). Los límites están en `Infrastructure/RateLimiting.cs`.
- La dirección del cliente sale de `ClientAddress`: la de la conexión o, si viene con el secreto compartido (`ClientIp:ForwardSecret`), el header `X-Client-Ip` que manda el frontend. IPv6 se agrupa por /64. Sin el secreto configurado, los límites por dirección de los endpoints que llama el frontend (`ThroughWebApp`) quedan apagados, porque todos los visitantes compartirían la dirección del servidor de Next.
- Usá siempre EF/LINQ o consultas parametrizadas. Nunca SQL concatenado.
- En el frontend, los segmentos de URL se arman con `apiPath`, que rechaza `..`, `/`, `?` y `#`.

## Credenciales de terceros (IOL)

- Se usan para un solo request: no se guardan, no se loguean y no se devuelven.
- Se limitan los intentos fallidos antes de llamar al tercero (`IolLoginFailures`), para no bloquear la cuenta del usuario.
- No se exponen por MCP.

## Errores y logs

- Un 500 devuelve `"Internal Server Error"`: ni stack trace ni mensaje interno (`ApiExceptionFilter`).
- Nada de contraseñas, tokens, emails completos ni bodies de auth en los logs.

## Dependencias

Antes de cada release:

```bash
cd frontend && npm audit --omit=dev
dotnet list api package --vulnerable --include-transitive
```

## Checklist para un PR que toca datos

- [ ] La consulta filtra por `userId` o por membresía.
- [ ] Si la migración crea una tabla, le activa RLS y le pone su policy.
- [ ] Hay un test de integración que prueba que otro usuario recibe 404 o 403.
- [ ] Todo número del usuario tiene tope y todo string tiene largo máximo.
- [ ] Los errores de usuario dan 4xx, nunca 500.
- [ ] No se loguea nada sensible.
- [ ] La regla vale igual por REST y por MCP.
