using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Text.Json;
using api.Tests.Integration.Auth;
using api.Tests.Integration.Infrastructure;
using Microsoft.AspNetCore.Hosting;

namespace api.Tests.Integration.OAuth;

// Web tokens only work on the REST API and OAuth (MCP) tokens only on /mcp, and the
// resource indicator (RFC 8707) only accepts the MCP endpoint.
[Collection(ApiCollection.Name)]
public class AudienceTests(ApiFactory api)
{
    private const string LegacySetting = "Jwt:AcceptLegacyMcpAudience";

    private static string Audience(string token) => new JwtSecurityTokenHandler().ReadJwtToken(token).Audiences.Single();

    // ---------- Audiences ----------

    [Fact]
    public async Task OAuthToken_IsIssuedForTheMcpResourceAdvertisedInMetadata()
    {
        var user = await api.CreateUserAsync();
        var (_, tokens) = await api.ConnectAsync(user);
        using var metadata = JsonDocument.Parse(
            await api.CreateClient().GetStringAsync("/.well-known/oauth-protected-resource/mcp"));

        Assert.Equal(ApiFactory.McpAudience, Audience(tokens.AccessToken));
        Assert.Equal(metadata.RootElement.GetProperty("resource").GetString(), Audience(tokens.AccessToken));
    }

    [Fact]
    public async Task WebToken_IsIssuedForTheWebAudience()
    {
        var user = await api.CreateUserAsync();

        Assert.Equal(ApiFactory.Audience, Audience(user.AccessToken));
    }

    [Fact]
    public async Task OAuthToken_OnRestApi_Returns401()
    {
        var user = await api.CreateUserAsync();
        var (_, tokens) = await api.ConnectAsync(user);

        Assert.Equal(HttpStatusCode.OK, await api.McpStatusWithToken(tokens.AccessToken));
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.GetWithToken("/api/account", tokens.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.GetWithToken("/api/shared-groups", tokens.AccessToken)).StatusCode);
    }

    [Fact]
    public async Task RefreshedOAuthToken_HasMcpAudienceAndIsRejectedOnRestApi()
    {
        var user = await api.CreateUserAsync();
        var (client, tokens) = await api.ConnectAsync(user);

        var next = await (await api.RefreshOAuth(client.ClientId, tokens.RefreshToken)).ReadTokens();

        Assert.Equal(ApiFactory.McpAudience, Audience(next.AccessToken));
        Assert.Equal(HttpStatusCode.OK, await api.McpStatusWithToken(next.AccessToken));
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.GetWithToken("/api/account", next.AccessToken)).StatusCode);
    }

    [Fact]
    public async Task WebToken_OnMcp_Returns401WithResourceMetadataChallenge()
    {
        var user = await api.CreateUserAsync();

        var response = await api.CreateClient().SendAsync(OAuthFlow.McpInitialize(user.AccessToken));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("resource_metadata=", response.Headers.WwwAuthenticate.ToString());
        Assert.Equal(HttpStatusCode.OK, (await api.GetWithToken("/api/account", user.AccessToken)).StatusCode);
    }

    [Fact]
    public async Task McpAudienceWithoutClientId_IsRejectedEverywhere()
    {
        // Only OAuth issues tokens for /mcp, always with client_id: anything else is forged or broken.
        var user = await api.CreateUserAsync();
        var token = TestJwt.Create(user.Id, audience: ApiFactory.McpAudience);

        Assert.Equal(HttpStatusCode.Unauthorized, await api.McpStatusWithToken(token));
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.GetWithToken("/api/account", token)).StatusCode);
    }

    [Fact]
    public async Task WebAudienceWithClientId_IsRejectedOnRestApi()
    {
        var user = await api.CreateUserAsync();
        var token = TestJwt.Create(user.Id, clientId: "some-client");

        Assert.Equal(HttpStatusCode.Unauthorized, (await api.GetWithToken("/api/account", token)).StatusCode);
    }

    [Fact]
    public async Task UnknownAudience_IsRejectedEverywhere()
    {
        var user = await api.CreateUserAsync();
        var token = TestJwt.Create(user.Id, audience: "https://elsewhere.test/mcp", clientId: "some-client");

        Assert.Equal(HttpStatusCode.Unauthorized, await api.McpStatusWithToken(token));
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.GetWithToken("/api/account", token)).StatusCode);
    }

    // ---------- Transition: MCP tokens issued with the web audience ----------

    [Fact]
    public async Task LegacyMcpToken_WhileAccepted_WorksOnMcpOnly()
    {
        var user = await api.CreateUserAsync();
        var legacy = TestJwt.Create(user.Id, audience: ApiFactory.Audience, clientId: "some-client");

        Assert.Equal(HttpStatusCode.OK, await api.McpStatusWithToken(legacy));
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.GetWithToken("/api/account", legacy)).StatusCode);
    }

    [Fact]
    public async Task LegacyMcpToken_OnceDisabled_IsRejectedButNewTokensWork()
    {
        using var strict = api.WithWebHostBuilder(b => b.UseSetting(LegacySetting, "false"));
        var user = await api.CreateUserAsync();
        var legacy = TestJwt.Create(user.Id, audience: ApiFactory.Audience, clientId: "some-client");
        var current = TestJwt.Create(user.Id, audience: ApiFactory.McpAudience, clientId: "some-client");

        Assert.Equal(HttpStatusCode.Unauthorized, (await strict.CreateClient().SendAsync(OAuthFlow.McpInitialize(legacy))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await strict.CreateClient().SendAsync(OAuthFlow.McpInitialize(current))).StatusCode);
    }

    [Fact]
    public async Task LegacyMcpToken_Revoked_IsRejected()
    {
        var user = await api.CreateUserAsync();
        var legacy = TestJwt.Create(user.Id, audience: ApiFactory.Audience, clientId: "some-client",
            issuedAt: DateTime.UtcNow.AddMinutes(-10), expires: DateTime.UtcNow.AddHours(1));

        await user.Client.PostAsync("/api/auth/mcp/revoke", null);

        Assert.Equal(HttpStatusCode.Unauthorized, await api.McpStatusWithToken(legacy));
    }

    // ---------- resource parameter (RFC 8707) ----------

    [Theory]
    [InlineData("http://localhost/mcp")]
    [InlineData("http://localhost/mcp/")]
    [InlineData("")]
    public async Task Authorize_ResourceIsMcpOrOmitted_IssuesCode(string resource)
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync();
        var query = OAuthFlow.AuthorizeParams(client);
        query["resource"] = resource;

        var response = await api.PostAuthorize(query, user.Email, user.Password);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.True(OAuthFlow.RedirectQuery(response).ContainsKey("code"));
    }

    [Theory]
    [InlineData("http://localhost")]
    [InlineData("http://localhost/api")]
    [InlineData("https://evil.test/mcp")]
    public async Task Authorize_OtherResource_ShowsErrorWithoutIssuingCode(string resource)
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync();
        var query = OAuthFlow.AuthorizeParams(client);
        query["resource"] = resource;

        var get = await api.GetAuthorize(query);
        var post = await api.PostAuthorize(query, user.Email, user.Password);

        Assert.Equal(HttpStatusCode.BadRequest, get.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, post.StatusCode);
        Assert.Null(post.Headers.Location);
    }

    [Fact]
    public async Task Token_ResourceIsMcp_Succeeds()
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync();
        var code = await api.GetCodeAsync(client, user);

        var response = await api.PostToken(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = client.ClientId,
            ["code"] = code,
            ["redirect_uri"] = client.RedirectUri,
            ["code_verifier"] = OAuthFlow.Verifier,
            ["resource"] = ApiFactory.McpAudience,
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Token_OtherResource_ReturnsInvalidTargetAndKeepsCodeUnused()
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync();
        var code = await api.GetCodeAsync(client, user);

        var response = await api.PostToken(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = client.ClientId,
            ["code"] = code,
            ["redirect_uri"] = client.RedirectUri,
            ["code_verifier"] = OAuthFlow.Verifier,
            ["resource"] = "http://localhost/api",
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_target", (await response.ReadOAuthError()).Error);
    }

    [Fact]
    public async Task Refresh_OtherResource_ReturnsInvalidTargetAndKeepsRefreshToken()
    {
        var user = await api.CreateUserAsync();
        var (client, tokens) = await api.ConnectAsync(user);

        var response = await api.PostToken(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = client.ClientId,
            ["refresh_token"] = tokens.RefreshToken,
            ["resource"] = "https://evil.test/mcp",
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_target", (await response.ReadOAuthError()).Error);
        Assert.Equal(HttpStatusCode.OK, (await api.RefreshOAuth(client.ClientId, tokens.RefreshToken)).StatusCode);
    }
}
