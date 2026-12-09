using System.Net;
using System.Text.Json;
using api.Tests.Integration.Auth;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace api.Tests.Integration.OAuth;

// Dynamic client registration (RFC 7591) on /oauth/register.
[Collection(ApiCollection.Name)]
public class ClientRegistrationTests(ApiFactory api)
{
    [Fact]
    public async Task Register_PublicClient_Returns201WithoutSecret()
    {
        var response = await api.PostRegister(new { client_name = "Claude", redirect_uris = new[] { OAuthFlow.RedirectUri } });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        var clientId = root.GetProperty("client_id").GetString();
        Assert.False(string.IsNullOrEmpty(clientId));
        Assert.False(root.TryGetProperty("client_secret", out _));
        Assert.False(root.TryGetProperty("client_secret_expires_at", out _));
        Assert.Equal("none", root.GetProperty("token_endpoint_auth_method").GetString());
        Assert.Equal("Claude", root.GetProperty("client_name").GetString());
        Assert.Equal([OAuthFlow.RedirectUri], root.GetProperty("redirect_uris").EnumerateArray().Select(e => e.GetString()));
        Assert.InRange(root.GetProperty("client_id_issued_at").GetInt64(),
            DateTimeOffset.UtcNow.AddMinutes(-1).ToUnixTimeSeconds(), DateTimeOffset.UtcNow.AddMinutes(1).ToUnixTimeSeconds());

        await using var db = api.CreateDbContext();
        var stored = await db.OAuthClients.SingleAsync(c => c.ClientId == clientId);
        Assert.Null(stored.ClientSecretHash);
    }

    [Theory]
    [InlineData("client_secret_post")]
    [InlineData("client_secret_basic")]
    public async Task Register_ConfidentialClient_ReturnsSecretAndStoresOnlyItsHash(string method)
    {
        var client = await api.RegisterClientAsync(authMethod: method);

        Assert.False(string.IsNullOrEmpty(client.ClientSecret));
        await using var db = api.CreateDbContext();
        var stored = await db.OAuthClients.SingleAsync(c => c.ClientId == client.ClientId);
        Assert.Equal(TestHash.Sha256Hex(client.ClientSecret!), stored.ClientSecretHash);
    }

    [Fact]
    public async Task Register_ConfidentialClient_EchoesAuthMethodAndNeverExpiringSecret()
    {
        var response = await api.PostRegister(new
        {
            redirect_uris = new[] { OAuthFlow.RedirectUri }, token_endpoint_auth_method = "client_secret_basic",
        });

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("client_secret_basic", doc.RootElement.GetProperty("token_endpoint_auth_method").GetString());
        Assert.Equal(0, doc.RootElement.GetProperty("client_secret_expires_at").GetInt64());
    }

    [Theory]
    [InlineData("https://claude.ai/api/mcp/auth_callback")]
    [InlineData("https://claude.com/api/mcp/auth_callback")]
    [InlineData("https://chatgpt.com/connector_platform_oauth_redirect")]
    [InlineData("HTTPS://CLAUDE.AI/callback")]
    [InlineData("https://claude.ai:8443/callback?x=1")]
    [InlineData("http://localhost:6274/oauth/callback")]
    [InlineData("https://localhost/callback")]
    [InlineData("http://127.0.0.1:33418/callback")]
    [InlineData("http://[::1]:8080/callback")]
    public async Task Register_AllowedRedirectUri_Returns201(string uri)
    {
        var response = await api.PostRegister(new { redirect_uris = new[] { uri } });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    // The body Gemini's custom MCP connector sends: three relay hosts times two path shapes,
    // asking for client_secret_post.
    [Fact]
    public async Task Register_GeminiConnector_Returns201WithSecretAndAllSixUris()
    {
        var uris = new[] { "oauth-redirect-sandbox", "oauth-redirect-test", "oauth-redirect" }
            .SelectMany(host => new[] { "r", "a" }.Select(shape =>
                $"https://{host}.googleusercontent.com/{shape}/user_bound_custom-mcp-123-finance"))
            .ToArray();

        var response = await api.PostRegister(new
        {
            client_name = "Gemini", redirect_uris = uris, token_endpoint_auth_method = "client_secret_post",
            grant_types = new[] { "authorization_code", "refresh_token" }, response_types = new[] { "code" },
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(string.IsNullOrEmpty(doc.RootElement.GetProperty("client_secret").GetString()));
        Assert.Equal(uris, doc.RootElement.GetProperty("redirect_uris").EnumerateArray().Select(e => e.GetString()));
    }

    [Theory]
    [InlineData("http://claude.ai/callback")]            // not https
    [InlineData("https://evil.example/callback")]        // host not allowed
    [InlineData("https://claude.ai.evil.example/cb")]    // suffix trick
    [InlineData("https://evilclaude.ai/cb")]
    [InlineData("https://evil.googleusercontent.com/cb")] // only Google's OAuth relay hosts
    [InlineData("https://evil.example/https://claude.ai/cb")]
    [InlineData("https://localhost.evil.example/cb")]
    [InlineData("http://127.0.0.1.nip.io/cb")]
    [InlineData("https://claude.ai/cb#fragment")]        // fragments are forbidden (RFC 6749 3.1.2)
    [InlineData("javascript:alert(1)")]
    [InlineData("myapp://callback")]
    [InlineData("ftp://localhost/cb")]
    [InlineData("file:///etc/passwd")]
    [InlineData("/relative/callback")]
    [InlineData("not a uri")]
    [InlineData("")]
    public async Task Register_DisallowedRedirectUri_Returns400InvalidRedirectUri(string uri)
    {
        var response = await api.PostRegister(new { redirect_uris = new[] { uri } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_redirect_uri", (await response.ReadOAuthError()).Error);
    }

    [Fact]
    public async Task Register_OneBadUriAmongGoodOnes_Returns400AndStoresNothing()
    {
        var name = $"mixed-{Guid.NewGuid():N}";
        var response = await api.PostRegister(new
        {
            client_name = name, redirect_uris = new[] { OAuthFlow.RedirectUri, "https://evil.example/cb" },
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.False(await db.OAuthClients.AnyAsync(c => c.Name == name));
    }

    [Fact]
    public async Task Register_WithoutRedirectUris_Returns400()
    {
        var missing = await api.PostRegister(new { client_name = "x" });
        var empty = await api.PostRegister(new { client_name = "x", redirect_uris = Array.Empty<string>() });

        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal("invalid_redirect_uri", (await missing.ReadOAuthError()).Error);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal("invalid_redirect_uri", (await empty.ReadOAuthError()).Error);
    }

    [Fact]
    public async Task Register_TenRedirectUris_Returns201()
    {
        var uris = Enumerable.Range(0, 10).Select(i => $"https://claude.ai/cb/{i}").ToArray();
        Assert.Equal(HttpStatusCode.Created, (await api.PostRegister(new { redirect_uris = uris })).StatusCode);
    }

    [Fact]
    public async Task Register_MoreThanTenRedirectUris_Returns400()
    {
        var uris = Enumerable.Range(0, 11).Select(i => $"https://claude.ai/cb/{i}").ToArray();

        var response = await api.PostRegister(new { redirect_uris = uris });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_redirect_uri", (await response.ReadOAuthError()).Error);
    }

    [Fact]
    public async Task Register_RedirectUriLongerThan2048Chars_Returns400()
    {
        var uri = "https://claude.ai/" + new string('a', 2048);

        var response = await api.PostRegister(new { redirect_uris = new[] { uri } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_redirect_uri", (await response.ReadOAuthError()).Error);
    }

    [Fact]
    public async Task Register_DisallowedRedirectUri_IsNotEchoedInTheError()
    {
        var marker = $"marker{Guid.NewGuid():N}";

        var response = await api.PostRegister(new { redirect_uris = new[] { $"https://evil.example/{marker}" } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain(marker, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Register_BodyOver16KB_Returns413AndStoresNothing()
    {
        var name = $"big-{Guid.NewGuid():N}";
        var response = await api.PostRegister(new
        {
            client_name = name, redirect_uris = new[] { OAuthFlow.RedirectUri }, padding = new string('x', 17 * 1024),
        });

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.False(await db.OAuthClients.AnyAsync(c => c.Name == name));
    }

    [Fact]
    public async Task Register_BodyJustUnder16KB_Returns201()
    {
        var response = await api.PostRegister(new
        {
            redirect_uris = new[] { OAuthFlow.RedirectUri }, padding = new string('x', 15 * 1024),
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Theory]
    [InlineData("Claude\nINFO fake log line", "Claude INFO fake log line")]
    [InlineData("Claude\r\n\tDesktop", "Claude Desktop")]
    [InlineData("Cl\u0000au\u001bde", "Claude")]
    [InlineData("\u202Eevil\u202C name", "evil name")]
    [InlineData("a\u2028b", "a b")]
    public async Task Register_NameWithControlCharacters_IsStoredWithoutThem(string name, string expected)
    {
        var response = await api.PostRegister(new { client_name = name, redirect_uris = new[] { OAuthFlow.RedirectUri } });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(expected, doc.RootElement.GetProperty("client_name").GetString());
        await using var db = api.CreateDbContext();
        var clientId = doc.RootElement.GetProperty("client_id").GetString();
        Assert.Equal(expected, (await db.OAuthClients.SingleAsync(c => c.ClientId == clientId)).Name);
    }

    [Fact]
    public async Task Register_NameOnlyControlCharacters_UsesDefaultName()
    {
        var response = await api.PostRegister(new { client_name = "\n\r\t\u0007", redirect_uris = new[] { OAuthFlow.RedirectUri } });

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("MCP client", doc.RootElement.GetProperty("client_name").GetString());
    }

    [Theory]
    [InlineData("private_key_jwt")]
    [InlineData("client_secret_jwt")]
    [InlineData("whatever")]
    public async Task Register_UnsupportedAuthMethod_Returns400InvalidClientMetadata(string method)
    {
        var response = await api.PostRegister(new { redirect_uris = new[] { OAuthFlow.RedirectUri }, token_endpoint_auth_method = method });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_client_metadata", (await response.ReadOAuthError()).Error);
    }

    [Fact]
    public async Task Register_WithoutName_UsesDefaultName()
    {
        var response = await api.PostRegister(new { client_name = "   ", redirect_uris = new[] { OAuthFlow.RedirectUri } });

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("MCP client", doc.RootElement.GetProperty("client_name").GetString());
    }

    [Fact]
    public async Task Register_VeryLongName_IsTruncatedTo200Chars()
    {
        var response = await api.PostRegister(new { client_name = new string('x', 500), redirect_uris = new[] { OAuthFlow.RedirectUri } });

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(200, doc.RootElement.GetProperty("client_name").GetString()!.Length);
    }

    [Fact]
    public async Task Register_TwoClients_GetDifferentIds()
    {
        var a = await api.RegisterClientAsync();
        var b = await api.RegisterClientAsync();
        Assert.NotEqual(a.ClientId, b.ClientId);
    }

    [Fact]
    public async Task Register_NullRedirectUriEntry_Returns400()
    {
        var response = await api.CreateClient().PostAsync("/oauth/register",
            new StringContent("""{"redirect_uris":[null]}""", System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("""{"redirect_uris":"https://claude.ai/cb"}""")]
    [InlineData("""{"client_name":123,"redirect_uris":["https://claude.ai/cb"]}""")]
    public async Task Register_MalformedBody_Returns400(string body)
    {
        var response = await api.CreateClient().PostAsync("/oauth/register",
            new StringContent(body, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
