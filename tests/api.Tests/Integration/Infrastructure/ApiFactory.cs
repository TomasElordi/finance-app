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

    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:16")
        .WithDatabase("finance_tests")
        .WithUsername("tests")
        .WithPassword("tests")
        .Build();

    public string ConnectionString => _db.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _db.StartAsync();
        var cs = new Npgsql.NpgsqlConnectionStringBuilder(_db.GetConnectionString());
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
        // Every test registers users from the same address; RateLimitingTests turn it on.
        Environment.SetEnvironmentVariable("RateLimiting__Enabled", "false");
        // External price sources point nowhere unless a test sets up a stand-in.
        Environment.SetEnvironmentVariable("IOL_API_URL", "http://127.0.0.1:9");
        Environment.SetEnvironmentVariable("DOLAR_API_URL", "http://127.0.0.1:9");
        // Building the server runs the migrations (Program.cs).
        _ = Server;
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
