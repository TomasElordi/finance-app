# Guía de testing

## Cómo correr

```bash
dotnet test tests/api.Tests                                   # todo (necesita Docker)
dotnet test tests/api.Tests --filter "FullyQualifiedName!~Integration" # solo unitarios, sin Docker
cd frontend && npm run test                                   # Vitest
```

Los tests de integración levantan un Postgres en Docker (imagen `postgres:17`, la versión de Supabase) una sola vez por corrida. Nunca usan tu `.env`.

`ApiFactory` prepara la base igual que producción: crea el rol `finance_app` (`api/Database/app-role.sql`), aplica las migraciones con el usuario dueño, activa RLS en todas las tablas (como el trigger `ensure_rls` de Supabase) y vuelve a correr `app-role.sql`. La API de los tests se conecta como `finance_app`, sin `BYPASSRLS`, así que si falta un permiso o una policy falla un test y no producción. `Security/RowLevelSecurityTests` prueba el aislamiento directo en la base, tabla por tabla. `api.CreateDbContext()` usa el dueño, para preparar y revisar datos.

## Qué tipo de test escribir

| Qué | Dónde | Cómo |
|---|---|---|
| Cálculo puro (PPC, cuotas, deudas, formato) | `tests/api.Tests/Unit/` | Llamar al método `internal static` directamente |
| Un endpoint, sus validaciones y su autorización | `tests/api.Tests/Integration/<Dominio>/` | HTTP contra la API en memoria (`ApiFactory`) |
| Un service con dependencias externas (IOL, dólar) | `Integration/<Dominio>/` | Instanciar el service con un `HttpMessageHandler` falso y la DB de test |
| Tools MCP | `Integration/<Dominio>/` | Instanciar el tool con services de un scope y un `IHttpContextAccessor` con el usuario |
| Utils, `lib/` y actions del frontend | `frontend/**/x.test.ts` al lado del archivo | Vitest, mockeando `fetch`/`serverFetch` y `next/cache` |

## Test de integración modelo

```csharp
[Collection(ApiCollection.Name)]
public class ThingTests(ApiFactory api)
{
    [Fact]
    public async Task Delete_ThingOfAnotherUser_Returns404()
    {
        var owner = await api.CreateUserAsync();
        var other = await api.CreateUserAsync();
        var thing = await (await owner.Client.PostJson("/api/things", new { Name = "x" })).ReadData<ThingDto>();

        var response = await other.Client.DeleteAsync($"/api/things/{thing.Id}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.NotNull(await db.Things.FindAsync(thing.Id));
    }
}
```

- Cada test crea sus propios usuarios con `api.CreateUserAsync()`. Como todos los datos están separados por usuario, los tests no se pisan y no hace falta limpiar la DB.
- No dependas del orden de los tests ni de datos que creó otro test.
- `api.CreateDbContext()` sirve para preparar estados difíciles de lograr por HTTP y para verificar lo que quedó guardado.
- El rate limiting está desactivado en los tests. Para probarlo: `api.WithWebHostBuilder(b => b.UseSetting("RateLimiting:Enabled", "true"))`. Cada host así es como una instancia del Lambda aparte (su propio limitador en memoria, la misma base).
- Para que un request venga de una dirección dada: `client.FromAddress(ClientAddressExtensions.NewAddress())`. Usá una dirección nueva por test, así los contadores de un test no afectan a otro.
- Nombres: `Metodo_Escenario_ResultadoEsperado`.
- Assert de xUnit plano. `[Theory]` + `[InlineData]` para tablas de casos.

## Checklist de casos por endpoint o feature

- [ ] **Caso feliz**, verificando lo que se guardó, no solo el status.
- [ ] **Validaciones:** vacío, largo máximo y +1, negativo, cero, decimales de más, enum inválido, fecha futura, colección vacía o demasiado grande, duplicados.
- [ ] **Límites:** `Money.Max` pasa y `Money.Max + 0.01` da 400. Período `2000/1` y `2100/12` pasan; mes 0 o 13 da 400.
- [ ] **Aislamiento:** otro usuario no puede leer, editar, borrar ni referenciar el recurso (por ejemplo usar la cuenta ajena en un asiento). Espera 404 o 400, nunca 200 ni 500.
- [ ] **Sin token o con token inválido:** 401.
- [ ] **Paridad REST/MCP:** la misma entrada inválida se rechaza por los dos caminos.
- [ ] **Errores de terceros** (timeouts, respuestas raras): ni 500 ni datos a medio guardar.
- [ ] **Nada sensible** en la respuesta ni en los logs (con un `ILogger` que capture los mensajes).

## Bugs conocidos

Si un test documenta un bug que todavía no se arregló, marcalo `[Fact(Skip = "BUG: ...")]` (`it.skip("BUG: ...")` en el frontend) con el comportamiento correcto como expectativa. Al arreglar el bug, sacá el `Skip`. Ningún PR debería agregar skips sin abrir el issue correspondiente.
