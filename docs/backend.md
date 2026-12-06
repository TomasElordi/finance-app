# Guía de backend (`api/`)

## Capas

```
HTTP ──► Controller ──► IXService ──► AppDbContext (EF Core / Postgres)
MCP  ──► XTools ───────┘
```

| Capa | Responsabilidad | No hace |
|---|---|---|
| `Controllers/` | Ruta, `[Authorize]`, binding, armar `ApiResponse<T>` y el status de éxito (`Ok`, `Created`, `NoContent`, `NotFound` cuando el service devuelve `null`/`false`) | Reglas de negocio, try/catch, consultas a la DB |
| `Mcp/` | Describir el tool para el modelo, adaptar los parámetros a DTOs y formatear la respuesta como texto | Validaciones propias (si hace falta una, va en el service) |
| `Services/` | Validar, autorizar (que el recurso sea del usuario), calcular y persistir | Conocer HTTP |
| `DTOs/` | Contratos de entrada y salida. Las data annotations son solo una primera barrera de la API REST | — |
| `Models/` | Entidades de EF | Lógica que dependa de otros agregados |
| `Infrastructure/` | Piezas transversales: filtro de errores, claims, rate limiting | — |

### Controller modelo

```csharp
[Authorize]
[Route("api/things")]
public class ThingController(IThingService things) : ApiControllerBase
{
    [HttpGet("{id}")]
    public async Task<IActionResult> Get([FromRoute] Guid id) =>
        await things.GetAsync(UserId, id) is { } thing
            ? Ok(ApiResponse<ThingDto>.Ok(thing))
            : NotFound(ApiResponse<ThingDto>.Fail("Thing not found."));

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] ThingRequestDto request) =>
        Ok(ApiResponse<ThingDto>.Ok(await things.CreateAsync(UserId, request)));
}
```

- Nada de `Guid.Parse(User.FindFirst(...))`: usá `UserId`. En los tools MCP, `httpContextAccessor.HttpContext?.User.GetUserId()`.
- Nada de `try/catch`: `ApiExceptionFilter` convierte las excepciones así:

| Excepción | Status |
|---|---|
| `ValidationException`, `DuplicateEmailException` | 400 |
| `ForbiddenException` | 403 |
| `NotFoundException` | 404 |
| `ConflictException` | 409 |
| `TooManyAttemptsException` | 429 |
| cualquier otra | 500 con `"Internal Server Error"` (el detalle va solo al log) |

## Services

- Todo service tiene su interfaz en `Services/I<Nombre>.cs` y se registra como `AddScoped` en `Program.cs`.
- El primer parámetro de todo método público es `Guid userId`.
- **Valida todo lo que recibe**, aunque el DTO tenga annotations, porque MCP no pasa por model binding:
  - Strings: `Trim()`, largo mínimo y máximo.
  - Enums: `Enum.IsDefined`.
  - Montos: mayor que cero cuando corresponde, máximo 2 decimales cuando son pesos, y `Money.EnsureWithinLimit`.
  - Períodos: `Period.Validate(year, month)` antes de cualquier `new DateTime(year, month, 1)`.
  - Colecciones: tamaño máximo (por ejemplo `MaxHoldings`), sin duplicados.
  - Fechas: no futuras, si aplica.
- **"Hoy" es el día de Argentina**, no el de UTC (desde las 21:00 del último día del mes, UTC ya está en el mes siguiente). Usá `ArgentinaTime.Today(clock)` o `ArgentinaTime.CurrentPeriod(clock)` con el `TimeProvider` inyectado, nunca `DateTime.UtcNow` para calcular un día o un mes. En los tests, `api.At(instante)` o `new FixedClock(instante)` fijan el reloj. En el frontend, `argentinaToday()` de `src/shared/lib/argentina-date.ts`.
- **Meses cerrados:** los asientos de cierre no se editan y solo se puede borrar el último (eso reabre el mes). No se crean, editan ni borran asientos con fecha en un mes cerrado (`EntryService.EnsureMonthIsOpen`).
- **Ownership en la consulta**, no después:

  ```csharp
  // Bien: un id de otro usuario es indistinguible de uno inexistente.
  var item = await db.CardItems.FirstOrDefaultAsync(i => i.Id == id && i.UserId == userId)
      ?? throw new NotFoundException("Card item not found.");

  // Mal: confirma que el id existe y además es una consulta más.
  var item = await db.CardItems.FindAsync(id);
  if (item.UserId != userId) throw new ForbiddenException(...);
  ```

  En los grupos compartidos, la autorización es por membresía (`EnsureMemberAsync`). Validá también que los ids que vienen en el request (cuentas, personas, miembros, categorías) pertenezcan al mismo usuario o grupo.
- Los mensajes de las excepciones se le muestran al usuario: tienen que ser claros y no exponer datos internos.
- Extraé la lógica pura (cálculos, redondeos, simplificación de deudas) a métodos `internal static`, para poder testearla sin DB. El proyecto tiene `InternalsVisibleTo api.Tests`.
- Si un service pasa de ~400 líneas o mezcla responsabilidades (CRUD + cálculos + snapshots), separalo en clases más chicas.

## Dinero y números

- Siempre `decimal`, nunca `double`.
- `Money.Max` (un billón) es el tope de cualquier valor que ingrese el usuario: montos, precios, cantidades y tipos de cambio.
- Redondeá recién al final, con `decimal.Round(x, 2)`. Cuando se reparte un total (cuotas, splits), la suma de las partes tiene que dar exactamente el total.

## Tools MCP

- Un tool es un adaptador: arma el DTO y llama al mismo service que la API REST.
- Envolvé la llamada en `McpErrors.Run(...)`, para que los errores de dominio vuelvan como texto que el modelo puede explicar.
- Marcá `ReadOnly`, `Idempotent` o `Destructive` según corresponda, y en la descripción pedí confirmación antes de borrar.
- Nunca un tool que necesite credenciales de terceros (por ejemplo IOL).

## Datos y migraciones

- Cambio de modelo → `dotnet ef migrations add <Nombre>` desde `api/`. Revisá el SQL generado, y que nada borre datos sin querer.
- Las migraciones **no** corren al arrancar la app. En producción las aplica el workflow de deploy, una vez por deploy y antes de subir el código nuevo (`dotnet ef migrations bundle`, con el rol dueño de las tablas). Si una falla, el deploy se corta y queda la versión anterior.
- Por eso toda migración tiene que funcionar con el código que ya está desplegado: agregar columnas nullable o con default, tablas nuevas, índices. Borrar o renombrar algo va en dos deploys (primero el código deja de usarlo, después la migración lo saca).
- La app se conecta con el rol `finance_app` (`api/Database/app-role.sql`): solo lee y escribe filas, sin DDL y **con RLS**. Las tablas nuevas le quedan con permisos por los `DEFAULT PRIVILEGES`, pero cerradas hasta que tengan policy: toda migración que crea una tabla le agrega `ENABLE ROW LEVEL SECURITY` y una policy `TO finance_app` (por `user_id = (SELECT app_user_id())`, por el padre o por `app_is_group_member(group_id)`; ver `AddRowLevelSecurityPolicies`). Si una migración usa un schema que no sea `public`, hay que darle permisos a mano.
- El usuario le llega a Postgres en `app.user_id`, que setea `UserContextConnectionInterceptor` en cada conexión. Una consulta fuera de un request (sin `HttpContext`) no ve datos de usuarios.
- En local: `dotnet ef database update --connection "<connection string>"` desde `api/`.
- Índices para toda columna que se filtre seguido (`UserId`, `GroupId`).

## Logging

- Serilog con `UseSerilogRequestLogging()` registra método, ruta, status y duración de cada request.
- Usá logs estructurados (`{User}`, `{Id}`), nunca interpolación.
- Nunca loguees contraseñas, tokens, bodies de requests de auth ni emails completos (`MaskEmail`). Ante un error con una librería externa, logueá el tipo de la excepción, no el request.
