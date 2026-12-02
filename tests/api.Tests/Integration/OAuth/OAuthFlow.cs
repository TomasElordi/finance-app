using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using api.Tests.Integration.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;

namespace api.Tests.Integration.OAuth;

public sealed record RegisteredClient(string ClientId, string? ClientSecret, string RedirectUri);

public sealed class TokenResponse
{
    [JsonPropertyName("access_token")] public string AccessToken { get; set; } = "";
    [JsonPropertyName("token_type")] public string TokenType { get; set; } = "";
    [JsonPropertyName("expires_in")] public int ExpiresIn { get; set; }
    [JsonPropertyName("refresh_token")] public string RefreshToken { get; set; } = "";
}

public sealed class OAuthError
{
    [JsonPropertyName("error")] public string Error { get; set; } = "";
    [JsonPropertyName("error_description")] public string? ErrorDescription { get; set; }
}

// Drives the OAuth endpoints the way an MCP client (Claude) does.
public static class OAuthFlow
{
    // RFC 7636 appendix B example pair.
    public const string Verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk";
    public const string Challenge = "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM";
    public const string RedirectUri = "https://claude.ai/api/mcp/auth_callback";

    // Redirects must be inspected, not followed (they point at claude.ai).
    public static HttpClient NoRedirectClient(this ApiFactory api) =>
        api.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    public static Task<HttpResponseMessage> PostRegister(this ApiFactory api, object body) =>
        api.CreateClient().PostJson("/oauth/register", body);

    public static async Task<RegisteredClient> RegisterClientAsync(
        this ApiFactory api, string[]? redirectUris = null, string? authMethod = null, string? name = "Test MCP client")
    {
        var uris = redirectUris ?? [RedirectUri];
        var response = await api.PostRegister(new { client_name = name, redirect_uris = uris, token_endpoint_auth_method = authMethod });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var secret = doc.RootElement.GetProperty("client_secret");
        return new RegisteredClient(
            doc.RootElement.GetProperty("client_id").GetString()!,
            secret.ValueKind == JsonValueKind.Null ? null : secret.GetString(),
            uris[0]);
    }

    public static Dictionary<string, string> AuthorizeParams(
        RegisteredClient client, string? redirectUri = null, string challenge = Challenge, string? state = "xyz") =>
        new()
        {
            ["response_type"] = "code",
            ["client_id"] = client.ClientId,
            ["redirect_uri"] = redirectUri ?? client.RedirectUri,
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256",
            ["state"] = state ?? "",
            ["scope"] = "",
            ["resource"] = "http://localhost/mcp",
        };

    public static Task<HttpResponseMessage> GetAuthorize(this ApiFactory api, IDictionary<string, string> query) =>
        api.NoRedirectClient().GetAsync(QueryHelpers.AddQueryString("/oauth/authorize", query!));

    public static Task<HttpResponseMessage> PostAuthorize(
        this ApiFactory api, IDictionary<string, string> form, string? email, string? password, string action = "login")
    {
        var fields = new Dictionary<string, string>(form) { ["action"] = action };
        if (email is not null) fields["email"] = email;
        if (password is not null) fields["password"] = password;
        return api.NoRedirectClient().PostAsync("/oauth/authorize", new FormUrlEncodedContent(fields));
    }

    // Logs the user in on the authorize page and returns the code from the redirect.
    public static async Task<string> GetCodeAsync(
        this ApiFactory api, RegisteredClient client, TestUser user, string? redirectUri = null, string challenge = Challenge)
    {
        var response = await api.PostAuthorize(AuthorizeParams(client, redirectUri, challenge), user.Email, user.Password);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return RedirectQuery(response)["code"];
    }

    public static Dictionary<string, string> RedirectQuery(HttpResponseMessage response)
    {
        var location = response.Headers.Location!;
        return QueryHelpers.ParseQuery(location.Query).ToDictionary(kv => kv.Key, kv => kv.Value.ToString());
    }

    public static Task<HttpResponseMessage> PostToken(
        this ApiFactory api, Dictionary<string, string> form, (string Id, string Secret)? basic = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/oauth/token") { Content = new FormUrlEncodedContent(form) };
        if (basic is { } b)
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Uri.EscapeDataString(b.Id)}:{Uri.EscapeDataString(b.Secret)}")));
        return api.CreateClient().SendAsync(request);
    }

    public static Task<HttpResponseMessage> ExchangeCode(
        this ApiFactory api, string clientId, string code, string redirectUri = RedirectUri, string? verifier = Verifier,
        string? clientSecret = null)
    {
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = clientId,
            ["code"] = code,
            ["redirect_uri"] = redirectUri,
        };
        if (verifier is not null) form["code_verifier"] = verifier;
        if (clientSecret is not null) form["client_secret"] = clientSecret;
        return api.PostToken(form);
    }

    public static Task<HttpResponseMessage> RefreshOAuth(this ApiFactory api, string clientId, string refreshToken) =>
        api.PostToken(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = clientId,
            ["refresh_token"] = refreshToken,
        });

    // An MCP initialize request, the first thing a client sends to /mcp.
    public static HttpRequestMessage McpInitialize(string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"tests","version":"1.0"}}}""",
                Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    // Whether /mcp accepts the token.
    public static async Task<HttpStatusCode> McpStatusWithToken(this ApiFactory api, string token) =>
        (await api.CreateClient().SendAsync(McpInitialize(token))).StatusCode;

    // An HttpClient that talks to /mcp as an MCP client connected on behalf of the user.
    public static async Task<HttpClient> CreateMcpClientAsync(this ApiFactory api, TestUser user)
    {
        var (_, tokens) = await api.ConnectAsync(user);
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        return client;
    }

    // Register + authorize + exchange: an MCP client connected on behalf of the user.
    public static async Task<(RegisteredClient Client, TokenResponse Tokens)> ConnectAsync(this ApiFactory api, TestUser user)
    {
        var client = await api.RegisterClientAsync();
        var code = await api.GetCodeAsync(client, user);
        var response = await api.ExchangeCode(client.ClientId, code);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (client, await response.ReadTokens());
    }

    public static async Task<TokenResponse> ReadTokens(this HttpResponseMessage response) =>
        JsonSerializer.Deserialize<TokenResponse>(await response.Content.ReadAsStringAsync())!;

    public static async Task<OAuthError> ReadOAuthError(this HttpResponseMessage response) =>
        JsonSerializer.Deserialize<OAuthError>(await response.Content.ReadAsStringAsync())!;
}
