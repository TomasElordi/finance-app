using api.Data;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using api.Mcp;
using api.Services;
using api.Infrastructure;
using Serilog;
using System.Text.Json.Serialization;
using System.Security.Claims;

var builder = WebApplication.CreateBuilder(args);

// In AWS the secrets (POSTGRES_PASSWORD, Jwt/Key) live in SSM Parameter Store as SecureString
// under SSM_PARAMETER_PATH and are read once here, at cold start, so they never appear in the
// function's configuration. "/finance-app/Jwt/Key" becomes "Jwt:Key". Locally and in tests the
// variable isn't set and everything comes from environment variables, as before.
var ssmParameterPath = Environment.GetEnvironmentVariable("SSM_PARAMETER_PATH");
if (!string.IsNullOrEmpty(ssmParameterPath))
    builder.Configuration.AddSystemsManager(ssmParameterPath, optional: false);
builder.Services.AddAWSLambdaHosting(LambdaEventSource.HttpApi);

// Add services to the container.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<IJwtService, JwtService>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IAccountService, AccountService>();
builder.Services.AddScoped<IEntryService, EntryService>();
builder.Services.AddScoped<IBudgetService, BudgetService>();
builder.Services.AddScoped<IReportService, ReportService>();
builder.Services.AddScoped<ICardService, CardService>();
builder.Services.AddScoped<ICreditCardService, CreditCardService>();
builder.Services.AddScoped<ICashflowService, CashflowService>();
builder.Services.AddScoped<ICashflowEventService, CashflowEventService>();
builder.Services.AddScoped<ISharedGroupService, SharedGroupService>();
builder.Services.AddScoped<IInvestmentService, InvestmentService>();
builder.Services.AddScoped<IInvestmentQuoteService, InvestmentQuoteService>();
builder.Services.AddScoped<IInvestmentRateService, InvestmentRateService>();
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
builder.Services.AddHttpClient(InvestmentRateService.HistoryClient, c =>
{
    c.BaseAddress = new Uri((Environment.GetEnvironmentVariable("DOLAR_HISTORY_API_URL") ?? "https://api.argentinadatos.com").TrimEnd('/') + "/");
    c.Timeout = TimeSpan.FromSeconds(15);
});
builder.Services.AddScoped<IOAuthService, OAuthService>();
builder.Services.AddScoped<ITokenRevocationService, TokenRevocationService>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddApiRateLimiting(builder.Configuration);
builder.Services.AddMcpServer()
    .WithHttpTransport()
    .WithTools<EntryTools>()
    .WithTools<AccountGroupTools>()
    .WithTools<SharedExpenseTools>()
    .WithTools<CardTools>()
    .WithTools<ReportTools>()
    .WithTools<BudgetTools>()
    .WithTools<CashflowTools>()
    .WithTools<InvestmentTools>()
    .WithTools<InvestmentRateTools>();

// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

var dbHost = Environment.GetEnvironmentVariable("POSTGRES_HOST");
var dbPort = Environment.GetEnvironmentVariable("POSTGRES_PORT") ?? "5432";
var dbName = Environment.GetEnvironmentVariable("POSTGRES_DB");
var dbUser = Environment.GetEnvironmentVariable("POSTGRES_USER");
var dbPassword = builder.Configuration["POSTGRES_PASSWORD"];

// The database certificate is verified (chain to Supabase's root CA + hostname), so a
// man in the middle can't pose as the database. A local database with a self-signed
// certificate can opt out with POSTGRES_SSL_MODE=Require.
var sslMode = Environment.GetEnvironmentVariable("POSTGRES_SSL_MODE") ?? "VerifyFull";
var sslSettings = sslMode == "VerifyFull"
    ? $"SSL Mode=VerifyFull;Root Certificate={Path.Combine(AppContext.BaseDirectory, "Certificates", "supabase-root-2021-ca.crt")}"
    : $"SSL Mode={sslMode};Trust Server Certificate=true";

var connectionString = $"Host={dbHost};Port={dbPort};Database={dbName};Username={dbUser};Password={dbPassword};{sslSettings}";

builder.Services.AddSingleton<UserContextConnectionInterceptor>();
builder.Services.AddDbContext<AppDbContext>((services, options) =>
    options.UseNpgsql(connectionString).UseSnakeCaseNamingConvention()
        .AddInterceptors(services.GetRequiredService<UserContextConnectionInterceptor>()));

// Two bearer schemes with the same key and issuer but separate audiences (TokenAudiences):
// Web for the REST API, Mcp for /mcp. Requests pick the scheme by path, and each endpoint's
// policy also names its scheme, so a token is only ever checked against its own audience.
var jwtKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(builder.Configuration["Jwt:Key"]!));
TokenValidationParameters ValidationParameters(IEnumerable<string> audiences) => new()
{
    ValidateIssuer = true,
    ValidateAudience = true,
    ValidateLifetime = true,
    ValidateIssuerSigningKey = true,
    ValidIssuer = builder.Configuration["Jwt:Issuer"],
    ValidAudiences = audiences,
    IssuerSigningKey = jwtKey
};

// Access tokens are stateless JWTs: check the ones revoked before expiring (logout,
// disconnected MCP clients). Tokens without a jti can't be revoked, so they aren't accepted.
// MCP tokens carry client_id and web tokens don't: a token whose client_id doesn't match its
// scheme is rejected even if its audience does.
async Task ValidateToken(TokenValidatedContext context, bool mcp)
{
    var token = AccessTokenInfo.From(context.SecurityToken);
    var userIdValue = context.Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
    if (token is null || !Guid.TryParse(userIdValue, out var userId))
    {
        context.Fail("Token without jti or user.");
        return;
    }
    if (mcp != token.ClientId is not null)
    {
        context.Fail("Token issued for another audience.");
        return;
    }
    var revocation = context.HttpContext.RequestServices.GetRequiredService<ITokenRevocationService>();
    if (await revocation.IsRevokedAsync(userId, token))
    {
        context.Fail("Token revoked.");
        return;
    }
    context.HttpContext.Items[AccessTokenInfo.HttpContextKey] = token;
}

const string SelectByPath = "SelectByPath";
builder.Services.AddAuthentication(SelectByPath)
    .AddPolicyScheme(SelectByPath, null, options =>
        options.ForwardDefaultSelector = context =>
            context.Request.Path.StartsWithSegments(TokenAudiences.McpPath) ? TokenAudiences.McpScheme : TokenAudiences.WebScheme)
    .AddJwtBearer(TokenAudiences.WebScheme, options =>
    {
        options.TokenValidationParameters = ValidationParameters([TokenAudiences.Web(builder.Configuration)]);
        options.Events = new JwtBearerEvents { OnTokenValidated = context => ValidateToken(context, mcp: false) };
    })
    .AddJwtBearer(TokenAudiences.McpScheme, options =>
    {
        options.TokenValidationParameters = ValidationParameters([TokenAudiences.Mcp(builder.Configuration)]);
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = context => ValidateToken(context, mcp: true),
            // MCP clients discover how to log in from the 401 on /mcp (MCP authorization spec):
            // point them to the protected resource metadata served by OAuthController.
            OnChallenge = context =>
            {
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

builder.Services.AddAuthorization(options =>
{
    // [Authorize] on the controllers: web tokens only.
    options.DefaultPolicy = new AuthorizationPolicyBuilder(TokenAudiences.WebScheme).RequireAuthenticatedUser().Build();
    options.AddPolicy(TokenAudiences.McpPolicy, policy =>
        policy.AddAuthenticationSchemes(TokenAudiences.McpScheme).RequireAuthenticatedUser());
});

builder.Services.AddControllers(options => options.Filters.Add<ApiExceptionFilter>())
    .AddJsonOptions(options =>
    {
        // Names only: a number that isn't a member would deserialize as a raw value (StrictEnumConverter).
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
    });
builder.Host.UseSerilog((context, config) =>
{
    config.ReadFrom.Configuration(context.Configuration);
});

// Migrations don't run here: the deploy workflow applies them once, before deploying,
// with a role that can change the schema. The app's role can only read and write rows.
var app = builder.Build();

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
app.MapMcp(TokenAudiences.McpPath).RequireAuthorization(TokenAudiences.McpPolicy);

app.Run();
