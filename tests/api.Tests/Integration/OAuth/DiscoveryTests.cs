using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using api.Tests.Integration.Auth;
using api.Tests.Integration.Infrastructure;

namespace api.Tests.Integration.OAuth;

// How an MCP client finds out where to log in: the 401 on /mcp and the well-known documents.
[Collection(ApiCollection.Name)]
public class DiscoveryTests(ApiFactory api)
{
    private const string ExpectedChallenge =
        "Bearer resource_metadata=\"http://localhost/.well-known/oauth-protected-resource/mcp\"";

    private static HttpRequestMessage McpInitialize(string? token)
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

    [Fact]
    public async Task Mcp_WithoutToken_Returns401WithResourceMetadataChallenge()
    {
        var response = await api.CreateClient().SendAsync(McpInitialize(null));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(ExpectedChallenge, response.Headers.WwwAuthenticate.ToString());
    }

    [Fact]
    public async Task Mcp_ExpiredToken_Returns401WithResourceMetadataChallenge()
    {
        var user = await api.CreateUserAsync();
        var token = TestJwt.Create(user.Id, expires: DateTime.UtcNow.AddHours(-1));

        var response = await api.CreateClient().SendAsync(McpInitialize(token));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(ExpectedChallenge, response.Headers.WwwAuthenticate.ToString());
    }

    [Fact]
    public async Task Mcp_ValidOAuthToken_IsAccepted()
    {
        var user = await api.CreateUserAsync();
        var (_, tokens) = await api.ConnectAsync(user);

        var response = await api.CreateClient().SendAsync(McpInitialize(tokens.AccessToken));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("\"protocolVersion\"", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Mcp_RevokedOAuthToken_Returns401WithChallenge()
    {
        var user = await api.CreateUserAsync();
        var (_, tokens) = await api.ConnectAsync(user);
        await user.Client.PostAsync("/api/auth/mcp/revoke", null);

        var response = await api.CreateClient().SendAsync(McpInitialize(tokens.AccessToken));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(ExpectedChallenge, response.Headers.WwwAuthenticate.ToString());
    }

    [Theory]
    [InlineData("/.well-known/oauth-protected-resource")]
    [InlineData("/.well-known/oauth-protected-resource/mcp")]
    public async Task ProtectedResourceMetadata_IsPublicAndPointsToIssuer(string path)
    {
        var response = await api.CreateClient().GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        Assert.Equal("http://localhost/mcp", root.GetProperty("resource").GetString());
        Assert.Equal(["http://localhost"], root.GetProperty("authorization_servers").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(["header"], root.GetProperty("bearer_methods_supported").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task AuthorizationServerMetadata_ListsEndpointsAndCapabilities()
    {
        var response = await api.CreateClient().GetAsync("/.well-known/oauth-authorization-server");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        string[] Strings(string name) => root.GetProperty(name).EnumerateArray().Select(e => e.GetString()!).ToArray();

        Assert.Equal("http://localhost", root.GetProperty("issuer").GetString());
        Assert.Equal("http://localhost/oauth/authorize", root.GetProperty("authorization_endpoint").GetString());
        Assert.Equal("http://localhost/oauth/token", root.GetProperty("token_endpoint").GetString());
        Assert.Equal("http://localhost/oauth/register", root.GetProperty("registration_endpoint").GetString());
        Assert.Equal(["code"], Strings("response_types_supported"));
        Assert.Equal(["authorization_code", "refresh_token"], Strings("grant_types_supported"));
        // Only S256: "plain" PKCE must not be advertised.
        Assert.Equal(["S256"], Strings("code_challenge_methods_supported"));
        Assert.Equal(["none", "client_secret_post", "client_secret_basic"], Strings("token_endpoint_auth_methods_supported"));
        Assert.True(root.GetProperty("authorization_response_iss_parameter_supported").GetBoolean());
    }
}
