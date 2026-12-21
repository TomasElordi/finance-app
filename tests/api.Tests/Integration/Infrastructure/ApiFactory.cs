using System.Net.Http.Headers;
using System.Net.Http.Json;
using api.Data;
using api.DTOs;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace api.Tests.Integration.Infrastructure;

// One throwaway Postgres (Docker) and one in-memory API for the whole test run.
// Every test works with its own freshly registered users, and all data in the app is
// scoped by user, so tests don't step on each other and can run against the same database.
//
// The API never sees the developer's .env or appsettings.Development.json: the
// environment is "Testing" and every setting comes from here. That keeps the tests away
// from any real database.
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string JwtKey = "integration-tests-only-signing-key-0123456789abcdef";
    public const string Issuer = "http://localhost";
    public const string Audience = "finance-app-tests";
    // Tokens for MCP clients are issued for the MCP resource: {OAuth:Issuer}/mcp.
    public const string McpAudience = Issuer + "/mcp";
    // Lets a test say which client address a request comes from (ClientAddress), like the
    // web frontend does: see FromAddress.
    public const string ClientIpForwardSecret = "integration-tests-forward-secret";

    // The API connects with the same least-privilege role as in production.
    public const string AppRole = "finance_app";
    private const string AppRolePassword = "finance-app-tests";

    // Same major version as Supabase.
    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:17")
        .WithDatabase("finance_tests")
        .WithUsername("tests")
        .WithPassword("tests")
        .Build();

    // Owner of the tables (like postgres in Supabase): for arranging and checking data.
    public string ConnectionString => _db.GetConnectionString();

    // The role the API uses.
    public string AppConnectionString => new Npgsql.NpgsqlConnectionStringBuilder(ConnectionString)
    {
        Username = AppRole,
        Password = AppRolePassword
    }.ConnectionString;

    public async Task InitializeAsync()
    {
        await _db.StartAsync();
        await PrepareDatabaseAsync();
        var cs = new Npgsql.NpgsqlConnectionStringBuilder(AppConnectionString);
        // Program.cs reads the database settings straight from environment variables.
        Environment.SetEnvironmentVariable("POSTGRES_HOST", cs.Host);
        Environment.SetEnvironmentVariable("POSTGRES_PORT", cs.Port.ToString());
        Environment.SetEnvironmentVariable("POSTGRES_DB", cs.Database);
        Environment.SetEnvironmentVariable("POSTGRES_USER", cs.Username);
        Environment.SetEnvironmentVariable("POSTGRES_PASSWORD", cs.Password);
        Environment.SetEnvironmentVariable("POSTGRES_SSL_MODE", "Disable");
        Environment.SetEnvironmentVariable("Jwt__Key", JwtKey);
        Environment.SetEnvironmentVariable("Jwt__Issuer", Issuer);
        Environment.SetEnvironmentVariable("Jwt__Audience", Audience);
        Environment.SetEnvironmentVariable("OAuth__Issuer", Issuer);
        Environment.SetEnvironmentVariable("ClientIp__ForwardSecret", ClientIpForwardSecret);
        // Every test registers users from the same address; RateLimitingTests turn it on.
        Environment.SetEnvironmentVariable("RateLimiting__Enabled", "false");
        // External price sources point nowhere unless a test sets up a stand-in.
        Environment.SetEnvironmentVariable("IOL_API_URL", "http://127.0.0.1:9");
        Environment.SetEnvironmentVariable("DOLAR_API_URL", "http://127.0.0.1:9");
        Environment.SetEnvironmentVariable("DOLAR_HISTORY_API_URL", "http://127.0.0.1:9");
        _ = Server;
    }

    // What production does, in the same order: the app's role already exists (the row level
    // security policies are for it), the deploy applies the migrations as the owner, Supabase
    // turns on RLS for every table (ensure_rls event trigger) and api/Database/app-role.sql
    // sets up the app's role, without BYPASSRLS. Every test then runs as that role, so a
    // missing grant or policy fails here and not in production.
    private async Task PrepareDatabaseAsync()
    {
        var appRoleSql = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Database", "app-role.sql"));
        await using var connection = new Npgsql.NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await ExecuteAsync(connection, appRoleSql);

        await using (var db = CreateDbContext())
            await db.Database.MigrateAsync();

        await ExecuteAsync(connection, EnableRlsOnAllTablesSql);
        await ExecuteAsync(connection, appRoleSql);
        await ExecuteAsync(connection, $"ALTER ROLE {AppRole} PASSWORD '{AppRolePassword}'");
    }

    public const string EnableRlsOnAllTablesSql = """
        DO $$
        DECLARE t regclass;
        BEGIN
            FOR t IN SELECT c.oid FROM pg_class c
                     WHERE c.relnamespace = 'public'::regnamespace AND c.relkind = 'r'
            LOOP
                EXECUTE format('ALTER TABLE %s ENABLE ROW LEVEL SECURITY', t);
            END LOOP;
        END $$;
        """;

    private static async Task ExecuteAsync(Npgsql.NpgsqlConnection connection, string sql)
    {
        await using var command = new Npgsql.NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _db.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
    }

    // A DbContext on the test database, for arranging data and checking what was stored.
    public AppDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(ConnectionString)
            .UseSnakeCaseNamingConvention()
            .Options);

    public T GetService<T>(IServiceScope scope) where T : notnull => scope.ServiceProvider.GetRequiredService<T>();

    // Registers a brand-new user and returns a client authenticated as them.
    public async Task<TestUser> CreateUserAsync(string? name = null)
    {
        var client = CreateClient();
        var email = $"user-{Guid.NewGuid():N}@test.local";
        var password = "Password-123!";
        var response = await client.PostAsJsonAsync("/api/auth/register",
            new { Name = name ?? "Test User", Email = email, Password = password });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<AuthResponseDto>>(Json.Options);
        var auth = body!.Data!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return new TestUser(auth.User.Id, email, password, auth.AccessToken, auth.RefreshToken, client);
    }
}

public sealed record TestUser(Guid Id, string Email, string Password, string AccessToken, string RefreshToken, HttpClient Client);

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "api";
}

public static class ClientAddressExtensions
{
    // A random private address, so each test counts against its own limits.
    public static string NewAddress() =>
        $"10.{Random.Shared.Next(256)}.{Random.Shared.Next(256)}.{Random.Shared.Next(1, 255)}";

    // Every request of this client claims to come from the given address.
    public static HttpClient FromAddress(this HttpClient client, string address, string secret = ApiFactory.ClientIpForwardSecret)
    {
        client.DefaultRequestHeaders.Remove(api.Infrastructure.ClientAddress.AddressHeader);
        client.DefaultRequestHeaders.Remove(api.Infrastructure.ClientAddress.SecretHeader);
        client.DefaultRequestHeaders.Add(api.Infrastructure.ClientAddress.AddressHeader, address);
        client.DefaultRequestHeaders.Add(api.Infrastructure.ClientAddress.SecretHeader, secret);
        return client;
    }
}
