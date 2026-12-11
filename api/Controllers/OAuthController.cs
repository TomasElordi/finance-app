using api.Infrastructure;
using Microsoft.AspNetCore.RateLimiting;
using System.Net;
using System.Text;
using System.Text.Json.Serialization;
using api.Exceptions;
using api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;

namespace api.Controllers;

// OAuth 2.1 authorization server for MCP clients, following the MCP authorization spec:
// protected resource metadata (RFC 9728), authorization server metadata (RFC 8414),
// dynamic client registration (RFC 7591) and authorization code + PKCE.
// Connecting from Claude only needs the /mcp URL; everything else is discovered.
[ApiExplorerSettings(IgnoreApi = true)]
public class OAuthController(ILogger<OAuthController> logger, IOAuthService oauth, IAuthService auth, IConfiguration configuration, ClientAddress clientAddress)
    : ControllerBase
{
    private const string McpPath = TokenAudiences.McpPath;

    // Public origin of the API, e.g. https://xxx.execute-api.us-east-1.amazonaws.com.
    // Behind API Gateway the scheme comes from X-Forwarded-Proto.
    private string Issuer
    {
        get
        {
            var configured = configuration["OAuth:Issuer"];
            if (!string.IsNullOrEmpty(configured)) return configured.TrimEnd('/');
            var proto = Request.Headers["X-Forwarded-Proto"].FirstOrDefault()?.Split(',')[0].Trim() ?? Request.Scheme;
            return $"{proto}://{Request.Host}";
        }
    }

    // The canonical URI of the MCP server; tokens are issued with it as audience.
    private string McpResource => Issuer + McpPath;

    // ---------- Discovery ----------

    [HttpGet("/.well-known/oauth-protected-resource")]
    [HttpGet("/.well-known/oauth-protected-resource/mcp")]
    public IActionResult ProtectedResourceMetadata() => Ok(new
    {
        resource = McpResource,
        authorization_servers = new[] { Issuer },
        bearer_methods_supported = new[] { "header" },
        resource_name = "Finance App"
    });

    [HttpGet("/.well-known/oauth-authorization-server")]
    public IActionResult AuthorizationServerMetadata() => Ok(new
    {
        issuer = Issuer,
        authorization_endpoint = $"{Issuer}/oauth/authorize",
        token_endpoint = $"{Issuer}/oauth/token",
        registration_endpoint = $"{Issuer}/oauth/register",
        response_types_supported = new[] { "code" },
        grant_types_supported = new[] { "authorization_code", "refresh_token" },
        code_challenge_methods_supported = new[] { "S256" },
        token_endpoint_auth_methods_supported = new[] { "none", "client_secret_post", "client_secret_basic" },
        authorization_response_iss_parameter_supported = true
    });

    // ---------- Dynamic client registration ----------

    public class RegisterRequest
    {
        [JsonPropertyName("client_name")] public string? ClientName { get; set; }
        [JsonPropertyName("redirect_uris")] public List<string>? RedirectUris { get; set; }
        [JsonPropertyName("token_endpoint_auth_method")] public string? TokenEndpointAuthMethod { get; set; }
    }

    // A legitimate registration is well under 1 KB.
    public const int MaxRegistrationBodyBytes = 16 * 1024;

    [HttpPost("/oauth/register")]
    [EnableRateLimiting(RateLimiting.Registration)]
    [DurableRateLimit(RateLimiting.ClientRegistration)]
    [MaxRequestBodySize(MaxRegistrationBodyBytes)]
    public async Task<IActionResult> Register([FromBody] RegisterRequest? request)
    {
        // No [ApiController] here (OAuth errors have their own shape), so a body that can't be
        // bound arrives as null / invalid model state instead of an automatic 400.
        if (request is null || !ModelState.IsValid)
            return BadRequest(new { error = "invalid_client_metadata", error_description = "Invalid client metadata JSON." });
        try
        {
            var (client, secret) = await oauth.RegisterClientAsync(request.ClientName, request.RedirectUris, request.TokenEndpointAuthMethod);
            logger.LogInformation("OAuth client registered: {ClientName} ({ClientId})", client.Name, client.ClientId);
            NoStore();
            var body = new Dictionary<string, object?>
            {
                ["client_id"] = client.ClientId,
                ["client_id_issued_at"] = new DateTimeOffset(client.CreatedAt).ToUnixTimeSeconds(),
                ["client_name"] = client.Name,
                ["redirect_uris"] = client.RedirectUris,
                ["token_endpoint_auth_method"] = secret is null ? "none" : request.TokenEndpointAuthMethod,
                ["grant_types"] = new[] { "authorization_code", "refresh_token" },
                ["response_types"] = new[] { "code" }
            };
            // RFC 7591: a public client gets no secret, so both fields are omitted, not null.
            // Strict clients (ChatGPT) reject client_secret: null.
            if (secret is not null)
            {
                body["client_secret"] = secret;
                body["client_secret_expires_at"] = 0L;
            }
            return StatusCode(201, body);
        }
        catch (OAuthException ex)
        {
            logger.LogWarning("OAuth client registration rejected: {Error} {Description}", ex.Error, ex.Message);
            return BadRequest(new { error = ex.Error, error_description = ex.Message });
        }
    }

    // ---------- Authorization (login page) ----------

    // The same parameters arrive in the query (GET) and are echoed back in the login form (POST).
    public record AuthorizeRequest(
        string? ResponseType, string? ClientId, string? RedirectUri, string? State, string? Scope,
        string? Resource, string? CodeChallenge, string? CodeChallengeMethod)
    {
        public static AuthorizeRequest From(Func<string, string?> get) => new(
            get("response_type"), get("client_id"), get("redirect_uri"), get("state"), get("scope"),
            get("resource"), get("code_challenge"), get("code_challenge_method"));
    }

    [HttpGet("/oauth/authorize")]
    public async Task<IActionResult> Authorize()
    {
        var request = AuthorizeRequest.From(k => Request.Query.TryGetValue(k, out var v) ? v.ToString() : null);
        try
        {
            var client = await ValidateAsync(request);
            logger.LogInformation(
                "OAuth authorize opened by {ClientId}: redirect {Redirect}, scope {Scope}, state length {StateLength}, resource {HasResource}",
                client.ClientId, RedirectSummary(request.RedirectUri), request.Scope is null ? "(none)" : OAuthService.CleanClientName(request.Scope),
                request.State?.Length ?? 0, request.Resource is not null);
            return LoginPage(request, client.Name, email: null, error: null);
        }
        catch (OAuthException ex)
        {
            logger.LogWarning("OAuth authorize rejected for {ClientId}: {Error} {Description}",
                OAuthService.CleanClientName(request.ClientId), ex.Error, ex.Message);
            return ErrorPage(ex.Message);
        }
    }

    [HttpPost("/oauth/authorize")]
    [EnableRateLimiting(RateLimiting.Credentials)]
    [DurableRateLimit(RateLimiting.Login)]
    [Consumes("application/x-www-form-urlencoded")]
    public async Task<IActionResult> AuthorizeSubmit([FromForm] IFormCollection form)
    {
        var request = AuthorizeRequest.From(k => form.TryGetValue(k, out var v) ? v.ToString() : null);
        string? email = form["email"], password = form["password"], action = form["action"];
        Models.OAuthClient client;
        try
        {
            client = await ValidateAsync(request);
        }
        catch (OAuthException ex)
        {
            return ErrorPage(ex.Message);
        }

        if (action == "cancel")
            return RedirectToClient(request, ("error", "access_denied"));

        Models.User? user;
        try
        {
            user = string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password)
                ? null
                : await auth.ValidateCredentialsAsync(email, password, clientAddress.Resolve(HttpContext));
        }
        catch (TooManyAttemptsException ex)
        {
            logger.LogWarning("OAuth login locked for client {ClientId} after too many failures", client.ClientId);
            return LoginPage(request, client.Name, email, ex.Message);
        }
        if (user is null)
        {
            logger.LogInformation("OAuth login failed for client {ClientId}", client.ClientId);
            return LoginPage(request, client.Name, email, "Email o contraseña incorrectos.");
        }

        var code = await oauth.CreateAuthorizationCodeAsync(client, user.Id, request.RedirectUri!, request.CodeChallenge!);
        logger.LogInformation("OAuth authorization granted to {ClientId} by user {UserId}, redirecting to {Redirect}",
            client.ClientId, user.Id, RedirectSummary(request.RedirectUri));
        return RedirectToClient(request, ("code", code));
    }

    private async Task<Models.OAuthClient> ValidateAsync(AuthorizeRequest r)
    {
        var client = await oauth.ValidateAuthorizeRequestAsync(r.ClientId, r.RedirectUri, r.ResponseType, r.CodeChallenge, r.CodeChallengeMethod);
        oauth.ValidateResource(r.Resource, McpResource);
        return client;
    }

    private IActionResult RedirectToClient(AuthorizeRequest request, (string Key, string Value) result)
    {
        var query = new Dictionary<string, string?> { [result.Key] = result.Value, ["iss"] = Issuer };
        if (request.State is not null) query["state"] = request.State;
        return Redirect(QueryHelpers.AddQueryString(request.RedirectUri!, query));
    }

    // ---------- Token ----------

    [HttpPost("/oauth/token")]
    [EnableRateLimiting(RateLimiting.Credentials)]
    [Consumes("application/x-www-form-urlencoded")]
    public async Task<IActionResult> Token([FromForm] IFormCollection form)
    {
        NoStore();
        var (clientId, clientSecret) = ClientCredentials(form);
        try
        {
            oauth.ValidateResource(form["resource"], McpResource);
            var grantType = form["grant_type"].ToString();
            var result = grantType switch
            {
                "authorization_code" => await oauth.ExchangeCodeAsync(
                    clientId, clientSecret, form["code"], form["redirect_uri"], form["code_verifier"]),
                "refresh_token" => await oauth.RefreshAsync(clientId, clientSecret, form["refresh_token"]),
                _ => throw new OAuthException("unsupported_grant_type", "Unsupported grant_type.")
            };
            logger.LogInformation("OAuth token issued to {ClientId} via {GrantType}", clientId, grantType);
            return Ok(new
            {
                access_token = result.AccessToken,
                token_type = "Bearer",
                expires_in = result.ExpiresIn,
                refresh_token = result.RefreshToken
            });
        }
        catch (OAuthException ex)
        {
            logger.LogWarning("OAuth token request rejected for {ClientId} ({GrantType}): {Error} {Description}",
                OAuthService.CleanClientName(clientId), OAuthService.CleanClientName(form["grant_type"]), ex.Error, ex.Message);
            var body = new { error = ex.Error, error_description = ex.Message };
            if (ex.Error != "invalid_client")
                return BadRequest(body);
            // RFC 6749 5.2: a failed HTTP Basic client authentication must say how to authenticate.
            if (Request.Headers.Authorization.ToString().StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
                Response.Headers.WWWAuthenticate = "Basic realm=\"oauth\"";
            return Unauthorized(body);
        }
    }

    // Host and first path segment of a redirect_uri, for the logs: Gemini's relay paths carry
    // a per-user id after that segment (/r/user_bound_custom-mcp-...), which stays out.
    internal static string RedirectSummary(string? redirectUri)
    {
        if (!Uri.TryCreate(redirectUri, UriKind.Absolute, out var uri)) return "(invalid)";
        var segment = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return segment is null ? uri.Host : $"{uri.Host}/{segment}";
    }

    // client_secret_basic (Authorization header) or client_secret_post / public (form).
    private (string? Id, string? Secret) ClientCredentials(IFormCollection form)
    {
        var header = Request.Headers.Authorization.ToString();
        if (header.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(header[6..].Trim()));
                var separator = decoded.IndexOf(':');
                if (separator > 0)
                    return (Uri.UnescapeDataString(decoded[..separator]), Uri.UnescapeDataString(decoded[(separator + 1)..]));
            }
            catch (FormatException)
            {
                // Fall back to form credentials.
            }
        }
        var secret = form["client_secret"].ToString();
        return (form["client_id"], string.IsNullOrEmpty(secret) ? null : secret);
    }

    private void NoStore()
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers.Pragma = "no-cache";
    }

    // ---------- HTML ----------

    private ContentResult LoginPage(AuthorizeRequest r, string clientName, string? email, string? error)
    {
        static string E(string? v) => WebUtility.HtmlEncode(v ?? "");
        var redirectHost = Uri.TryCreate(r.RedirectUri, UriKind.Absolute, out var u) ? u.Host : "";

        var hidden = new StringBuilder();
        foreach (var (name, value) in new[]
                 {
                     ("response_type", r.ResponseType), ("client_id", r.ClientId), ("redirect_uri", r.RedirectUri),
                     ("state", r.State), ("scope", r.Scope), ("resource", r.Resource),
                     ("code_challenge", r.CodeChallenge), ("code_challenge_method", r.CodeChallengeMethod)
                 })
        {
            if (value is not null)
                hidden.Append($"<input type=\"hidden\" name=\"{name}\" value=\"{E(value)}\">");
        }

        var body = $"""
            <h1>Conectar con Finance App</h1>
            <p><strong>{E(clientName)}</strong> quiere acceder a tu cuenta para ver y cargar datos en tu nombre.</p>
            <p class="muted">Después de ingresar vas a volver a <strong>{E(redirectHost)}</strong>.</p>
            {(error is null ? "" : $"<p class=\"error\">{E(error)}</p>")}
            <form method="post" action="/oauth/authorize">
              {hidden}
              <label>Email<input type="email" name="email" value="{E(email)}" autocomplete="username" required autofocus></label>
              <label>Contraseña<input type="password" name="password" autocomplete="current-password" required></label>
              <button type="submit" name="action" value="login">Ingresar y autorizar</button>
              <button type="submit" name="action" value="cancel" class="secondary" formnovalidate>Cancelar</button>
            </form>
            """;
        return Html(body, 200);
    }

    private ContentResult ErrorPage(string message) =>
        Html($"""
            <h1>No se pudo conectar</h1>
            <p>La solicitud de autorización no es válida.</p>
            <p class="muted">{WebUtility.HtmlEncode(message)}</p>
            """, 400);

    private ContentResult Html(string body, int status)
    {
        NoStore();
        // The login page must never be framed (clickjacking) or leak the URL.
        Response.Headers.XFrameOptions = "DENY";
        Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; form-action 'self' https: http://localhost:* http://127.0.0.1:*; frame-ancestors 'none'";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        return new ContentResult
        {
            StatusCode = status,
            ContentType = "text/html; charset=utf-8",
            Content = $$"""
                <!doctype html>
                <html lang="es">
                <head>
                <meta charset="utf-8">
                <meta name="viewport" content="width=device-width, initial-scale=1">
                <title>Finance App</title>
                <style>
                  :root { color-scheme: light dark; --fg:#111; --bg:#f6f6f7; --card:#fff; --muted:#666; --border:#ddd; --accent:#111; --accent-fg:#fff; --error:#c0262d; }
                  @media (prefers-color-scheme: dark) { :root { --fg:#eee; --bg:#111; --card:#1b1b1d; --muted:#999; --border:#333; --accent:#eee; --accent-fg:#111; --error:#ff6b6b; } }
                  * { box-sizing: border-box; }
                  body { margin:0; min-height:100vh; display:flex; align-items:center; justify-content:center; padding:16px; background:var(--bg); color:var(--fg); font:15px/1.5 system-ui, sans-serif; }
                  main { width:100%; max-width:380px; background:var(--card); border:1px solid var(--border); border-radius:12px; padding:24px; }
                  h1 { font-size:20px; margin:0 0 12px; }
                  p { margin:0 0 12px; }
                  .muted { color:var(--muted); font-size:13px; }
                  .error { color:var(--error); }
                  form { display:flex; flex-direction:column; gap:12px; margin-top:16px; }
                  label { display:flex; flex-direction:column; gap:4px; font-size:13px; font-weight:500; }
                  input { font:inherit; padding:8px 10px; border:1px solid var(--border); border-radius:8px; background:transparent; color:inherit; }
                  button { font:inherit; font-weight:500; padding:9px; border-radius:8px; border:1px solid var(--accent); background:var(--accent); color:var(--accent-fg); cursor:pointer; }
                  button.secondary { background:transparent; color:var(--fg); border-color:var(--border); }
                </style>
                </head>
                <body><main>{{body}}</main></body>
                </html>
                """
        };
    }
}
