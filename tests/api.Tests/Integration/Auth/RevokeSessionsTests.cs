using System.Net;
using api.DTOs;
using api.Tests.Integration.Infrastructure;
using api.Tests.Integration.OAuth;
using Microsoft.EntityFrameworkCore;

namespace api.Tests.Integration.Auth;

// POST /api/auth/sessions/revoke: closes every web session of the user.
[Collection(ApiCollection.Name)]
public class RevokeSessionsTests(ApiFactory api)
{
    private static Task<HttpResponseMessage> Revoke(TestUser user) => user.Client.PostAsync("/api/auth/sessions/revoke", null);

    private Task<HttpResponseMessage> Refresh(string refreshToken) =>
        api.CreateClient().PostJson("/api/auth/refresh", new { RefreshToken = refreshToken });

    private async Task<AuthResponseDto> LoginAgain(TestUser user) =>
        await (await api.CreateClient().PostJson("/api/auth/login", new { user.Email, user.Password })).ReadData<AuthResponseDto>();

    [Fact]
    public async Task RevokeSessions_RejectsEveryWebAccessTokenAndRefreshToken()
    {
        var user = await api.CreateUserAsync();
        var otherSession = await LoginAgain(user);

        var response = await Revoke(user);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True((await response.ReadApi<object>()).Success);
        Assert.Equal(HttpStatusCode.Unauthorized, (await user.Client.GetAsync("/api/account")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.GetWithToken("/api/account", otherSession.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Refresh(user.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Refresh(otherSession.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task RevokeSessions_DeletesRefreshTokensAndSetsTimestamp()
    {
        var user = await api.CreateUserAsync();
        var before = DateTime.UtcNow.AddSeconds(-1);

        await Revoke(user);

        await using var db = api.CreateDbContext();
        Assert.False(await db.RefreshToken.AnyAsync(r => r.UserId == user.Id));
        var at = await db.Users.Where(u => u.Id == user.Id).Select(u => u.WebTokensRevokedAt).SingleAsync();
        Assert.NotNull(at);
        Assert.InRange(at.Value, before, DateTime.UtcNow.AddSeconds(1));
    }

    [Fact]
    public async Task RevokeSessions_WebTokenIssuedBeforeRevocation_IsRejected()
    {
        // A token whose refresh token is gone already: only iat vs WebTokensRevokedAt decides.
        var user = await api.CreateUserAsync();
        var token = TestJwt.Create(user.Id, issuedAt: DateTime.UtcNow.AddMinutes(-5), expires: DateTime.UtcNow.AddMinutes(10));
        Assert.Equal(HttpStatusCode.OK, (await api.GetWithToken("/api/account", token)).StatusCode);

        await Revoke(user);

        Assert.Equal(HttpStatusCode.Unauthorized, (await api.GetWithToken("/api/account", token)).StatusCode);
    }

    [Fact]
    public async Task RevokeSessions_LoginAfterwards_Works()
    {
        var user = await api.CreateUserAsync();
        await Revoke(user);
        // iat has second precision and tokens issued in the revocation second are rejected.
        await Task.Delay(TimeSpan.FromSeconds(1.1));

        var auth = await LoginAgain(user);

        Assert.Equal(HttpStatusCode.OK, (await api.GetWithToken("/api/account", auth.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Refresh(auth.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task RevokeSessions_LeavesMcpClientsConnected()
    {
        var user = await api.CreateUserAsync();
        var (client, tokens) = await api.ConnectAsync(user);

        await Revoke(user);

        Assert.Equal(HttpStatusCode.OK, await api.McpStatusWithToken(tokens.AccessToken));
        Assert.Equal(HttpStatusCode.OK, (await api.RefreshOAuth(client.ClientId, tokens.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task RevokeMcpClients_LeavesWebTokensIssuedBeforeWorking()
    {
        // The two timestamps are independent: disconnecting MCP doesn't close web sessions.
        var user = await api.CreateUserAsync();
        var token = TestJwt.Create(user.Id, issuedAt: DateTime.UtcNow.AddMinutes(-5), expires: DateTime.UtcNow.AddMinutes(10));

        await user.Client.PostAsync("/api/auth/mcp/revoke", null);

        Assert.Equal(HttpStatusCode.OK, (await api.GetWithToken("/api/account", token)).StatusCode);
    }

    [Fact]
    public async Task RevokeSessions_DoesNotAffectOtherUsers()
    {
        var user = await api.CreateUserAsync();
        var other = await api.CreateUserAsync();

        await Revoke(user);

        Assert.Equal(HttpStatusCode.OK, (await other.Client.GetAsync("/api/account")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Refresh(other.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task RevokeSessions_WithoutToken_Returns401()
    {
        var response = await api.CreateClient().PostAsync("/api/auth/sessions/revoke", null);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task RevokeSessions_WithMcpToken_Returns401()
    {
        var user = await api.CreateUserAsync();
        var (_, tokens) = await api.ConnectAsync(user);

        var response = await api.CreateClient().SendAsync(new HttpRequestMessage(HttpMethod.Post, "/api/auth/sessions/revoke")
        {
            Headers = { Authorization = new("Bearer", tokens.AccessToken) },
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
