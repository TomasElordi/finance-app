using api.Data;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using api.Mcp;
using api.Services;
using api.Infrastructure;
using Serilog;
using System.Text.Json.Serialization;
using System.Security.Claims;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddAWSLambdaHosting(LambdaEventSource.HttpApi);

// Add services to the container.
builder.Services.AddScoped<IJwtService, JwtService>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IAccountService, AccountService>();
builder.Services.AddScoped<IEntryService, EntryService>();
builder.Services.AddScoped<IBudgetService, BudgetService>();
builder.Services.AddScoped<IReportService, ReportService>();
builder.Services.AddScoped<ICardService, CardService>();
builder.Services.AddScoped<ISharedGroupService, SharedGroupService>();
builder.Services.AddScoped<IInvestmentService, InvestmentService>();
builder.Services.AddScoped<IInvestmentQuoteService, InvestmentQuoteService>();
// Base URLs are overridable so the quote flow can be tested against a local stand-in.
builder.Services.AddHttpClient(InvestmentQuoteService.IolClient, c =>
{
    c.BaseAddress = new Uri((Environment.GetEnvironmentVariable("IOL_API_URL") ?? "https://api.invertironline.com").TrimEnd('/') + "/");
    c.Timeout = TimeSpan.FromSeconds(10);
});
builder.Services.AddHttpClient(InvestmentQuoteService.DollarClient, c =>
{
    c.BaseAddress = new Uri((Environment.GetEnvironmentVariable("DOLAR_API_URL") ?? "https://dolarapi.com").TrimEnd('/') + "/");
    c.Timeout = TimeSpan.FromSeconds(8);
});
builder.Services.AddScoped<IOAuthService, OAuthService>();
builder.Services.AddScoped<ITokenRevocationService, TokenRevocationService>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddApiRateLimiting(builder.Configuration);
builder.Services.AddMcpServer()
    .WithHttpTransport()
    .WithTools<EntryTools>()
    .WithTools<SharedExpenseTools>()
    .WithTools<CardTools>()
    .WithTools<ReportTools>()
    .WithTools<BudgetTools>()
    .WithTools<InvestmentTools>();

// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

var dbHost = Environment.GetEnvironmentVariable("POSTGRES_HOST");
var dbPort = Environment.GetEnvironmentVariable("POSTGRES_PORT") ?? "5432";
var dbName = Environment.GetEnvironmentVariable("POSTGRES_DB");
var dbUser = Environment.GetEnvironmentVariable("POSTGRES_USER");
var dbPassword = Environment.GetEnvironmentVariable("POSTGRES_PASSWORD");

// The database certificate is verified (chain to Supabase's root CA + hostname), so a
// man in the middle can't pose as the database. A local database with a self-signed
// certificate can opt out with POSTGRES_SSL_MODE=Require.
var sslMode = Environment.GetEnvironmentVariable("POSTGRES_SSL_MODE") ?? "VerifyFull";
var sslSettings = sslMode == "VerifyFull"
    ? $"SSL Mode=VerifyFull;Root Certificate={Path.Combine(AppContext.BaseDirectory, "Certificates", "supabase-root-2021-ca.crt")}"
    : $"SSL Mode={sslMode};Trust Server Certificate=true";

var connectionString = $"Host={dbHost};Port={dbPort};Database={dbName};Username={dbUser};Password={dbPassword};{sslSettings}";

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(connectionString).UseSnakeCaseNamingConvention());

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(builder.Configuration["Jwt:Key"]!))
        };
        // MCP clients discover how to log in from the 401 on /mcp (MCP authorization spec):
        // point them to the protected resource metadata served by OAuthController.
        options.Events = new JwtBearerEvents
        {
            // Access tokens are stateless JWTs: check the ones revoked before expiring
            // (logout, disconnected MCP clients). Tokens without a jti can't be revoked,
            // so they aren't accepted.
            OnTokenValidated = async context =>
            {
                var token = AccessTokenInfo.From(context.SecurityToken);
                var userIdValue = context.Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (token is null || !Guid.TryParse(userIdValue, out var userId))
                {
                    context.Fail("Token without jti or user.");
                    return;
                }
                var revocation = context.HttpContext.RequestServices.GetRequiredService<ITokenRevocationService>();
                if (await revocation.IsRevokedAsync(userId, token))
                {
                    context.Fail("Token revoked.");
                    return;
                }
                context.HttpContext.Items[AccessTokenInfo.HttpContextKey] = token;
            },
            OnChallenge = context =>
            {
                if (!context.Request.Path.StartsWithSegments("/mcp"))
                    return Task.CompletedTask;
                var request = context.Request;
                var proto = request.Headers["X-Forwarded-Proto"].FirstOrDefault()?.Split(',')[0].Trim() ?? request.Scheme;
                var issuer = builder.Configuration["OAuth:Issuer"]?.TrimEnd('/') ?? $"{proto}://{request.Host}";
                context.HandleResponse();
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.Headers.WWWAuthenticate =
                    $"Bearer resource_metadata=\"{issuer}/.well-known/oauth-protected-resource/mcp\"";
                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddControllers(options => options.Filters.Add<ApiExceptionFilter>())
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });
builder.Host.UseSerilog((context, config) =>
{
    config.ReadFrom.Configuration(context.Configuration);
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.Migrate();
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

// HTTPS handled by API Gateway in Lambda
if (!app.Environment.IsProduction()) app.UseHttpsRedirection();

app.UseSerilogRequestLogging();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapControllers();
app.MapMcp("/mcp").RequireAuthorization();

app.Run();
