using System.Net;
using api.DTOs;
using api.Tests.Integration.Auth;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace api.Tests.Integration.OAuth;

// POST /api/auth/mcp/revoke: disconnects every MCP (OAuth) client of the user.
[Collection(ApiCollection.Name)]
public class McpRevocationTests(ApiFactory api)
{
    private static Task<HttpResponseMessage> Revoke(TestUser user) => user.Client.PostAsync("/api/auth/mcp/revoke", null);

    [Fact]
    public async Task RevokeMcpClients_TwoConnectedClients_ReturnsCountAndRejectsTheirAccessTokens()
    {
        var user = await api.CreateUserAsync();
        var (_, first) = await api.ConnectAsync(user);
        var (_, second) = await api.ConnectAsync(user);

        var response = await Revoke(user);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, (await response.ReadData<RevokeMcpResponseDto>()).Clients);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.GetWithToken("/api/account", first.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.GetWithToken("/api/account", second.AccessToken)).StatusCode);
    }

    [Fact]
    public async Task RevokeMcpClients_SameClientAuthorizedTwice_CountsItOnce()
    {
        var user = await api.CreateUserAsync();
        var (client, _) = await api.ConnectAsync(user);
        // A second authorization of the same client leaves two refresh tokens for it.
        var code = await api.GetCodeAsync(client, user);
        await api.ExchangeCode(client.ClientId, code);

        var response = await Revoke(user);

        Assert.Equal(1, (await response.ReadData<RevokeMcpResponseDto>()).Clients);
    }

    [Fact]
    public async Task RevokeMcpClients_NoClients_ReturnsZero()
    {
        var user = await api.CreateUserAsync();

        var response = await Revoke(user);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, (await response.ReadData<RevokeMcpResponseDto>()).Clients);
    }

    [Fact]
    public async Task RevokeMcpClients_DeletesRefreshTokens()
    {
        var user = await api.CreateUserAsync();
        var (client, tokens) = await api.ConnectAsync(user);

        await Revoke(user);

        var refresh = await api.RefreshOAuth(client.ClientId, tokens.RefreshToken);
        Assert.Equal(HttpStatusCode.BadRequest, refresh.StatusCode);
        Assert.Equal("invalid_grant", (await refresh.ReadOAuthError()).Error);
        await using var db = api.CreateDbContext();
        Assert.False(await db.OAuthRefreshTokens.AnyAsync(t => t.UserId == user.Id));
    }

    [Fact]
    public async Task RevokeMcpClients_PendingAuthorizationCode_IsInvalidated()
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync();
        var code = await api.GetCodeAsync(client, user);

        await Revoke(user);

        var response = await api.ExchangeCode(client.ClientId, code);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_grant", (await response.ReadOAuthError()).Error);
    }

    [Fact]
    public async Task RevokeMcpClients_KeepsWebSessionWorking()
    {
        var user = await api.CreateUserAsync();
        await api.ConnectAsync(user);

        await Revoke(user);

        Assert.Equal(HttpStatusCode.OK, (await user.Client.GetAsync("/api/account")).StatusCode);
        var refresh = await api.CreateClient().PostJson("/api/auth/refresh", new { user.RefreshToken });
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
    }

    [Fact]
    public async Task RevokeMcpClients_DoesNotAffectOtherUsers()
    {
        var user = await api.CreateUserAsync();
        var other = await api.CreateUserAsync();
        await api.ConnectAsync(user);
        var (otherClient, otherTokens) = await api.ConnectAsync(other);

        await Revoke(user);

        Assert.Equal(HttpStatusCode.OK, (await api.GetWithToken("/api/account", otherTokens.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await api.RefreshOAuth(otherClient.ClientId, otherTokens.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task RevokeMcpClients_SetsRevocationTimestamp()
    {
        var user = await api.CreateUserAsync();
        var before = DateTime.UtcNow.AddSeconds(-1);

        await Revoke(user);

        await using var db = api.CreateDbContext();
        var at = await db.Users.Where(u => u.Id == user.Id).Select(u => u.McpTokensRevokedAt).SingleAsync();
        Assert.NotNull(at);
        Assert.InRange(at.Value, before, DateTime.UtcNow.AddSeconds(1));
    }

    [Fact]
    public async Task RevokeMcpClients_TokenWithClientIdIssuedBeforeRevocation_IsRejected()
    {
        // Covers tokens whose refresh token is gone already: only iat vs McpTokensRevokedAt decides.
        var user = await api.CreateUserAsync();
        var token = TestJwt.Create(user.Id, clientId: "some-client", issuedAt: DateTime.UtcNow.AddMinutes(-10),
            expires: DateTime.UtcNow.AddHours(1));
        Assert.Equal(HttpStatusCode.OK, (await api.GetWithToken("/api/account", token)).StatusCode);

        await Revoke(user);

        Assert.Equal(HttpStatusCode.Unauthorized, (await api.GetWithToken("/api/account", token)).StatusCode);
    }

    [Fact]
    public async Task RevokeMcpClients_ReconnectingAfterwards_Works()
    {
        var user = await api.CreateUserAsync();
        await api.ConnectAsync(user);
        await Revoke(user);
        // iat has second precision and tokens issued in the revocation second are rejected.
        await Task.Delay(TimeSpan.FromSeconds(1.1));

        var (client, tokens) = await api.ConnectAsync(user);

        Assert.Equal(HttpStatusCode.OK, (await api.GetWithToken("/api/account", tokens.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await api.RefreshOAuth(client.ClientId, tokens.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task RevokeMcpClients_WithoutToken_Returns401()
    {
        var response = await api.CreateClient().PostAsync("/api/auth/mcp/revoke", null);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Logout_WithMcpConnected_LeavesMcpClientConnected()
    {
        var user = await api.CreateUserAsync();
        var (client, tokens) = await api.ConnectAsync(user);

        await user.Client.PostAsync("/api/auth/logout", null);

        Assert.Equal(HttpStatusCode.OK, (await api.GetWithToken("/api/account", tokens.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await api.RefreshOAuth(client.ClientId, tokens.RefreshToken)).StatusCode);
    }
}
