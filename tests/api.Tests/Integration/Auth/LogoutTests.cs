using System.IdentityModel.Tokens.Jwt;
using System.Net;
using api.DTOs;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace api.Tests.Integration.Auth;

[Collection(ApiCollection.Name)]
public class LogoutTests(ApiFactory api)
{
    private Task<HttpResponseMessage> Refresh(string refreshToken) =>
        api.CreateClient().PostJson("/api/auth/refresh", new { RefreshToken = refreshToken });

    [Fact]
    public async Task Logout_Authenticated_Returns204AndRevokesCurrentAccessToken()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.PostAsync("/api/auth/logout", null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await user.Client.GetAsync("/api/account")).StatusCode);
    }

    [Fact]
    public async Task Logout_StoresJtiOfRevokedTokenWithItsExpiry()
    {
        var user = await api.CreateUserAsync();
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(user.AccessToken);

        await user.Client.PostAsync("/api/auth/logout", null);

        await using var db = api.CreateDbContext();
        var row = await db.RevokedTokens.SingleAsync(r => r.Jti == jwt.Id);
        Assert.Equal(jwt.ValidTo, row.ExpiresAt, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task Logout_WithRefreshToken_RevokesOnlyThatSessionsRefreshToken()
    {
        var user = await api.CreateUserAsync();
        var otherSession = await (await api.CreateClient().PostJson("/api/auth/login",
            new { user.Email, user.Password })).ReadData<AuthResponseDto>();

        var response = await user.Client.PostJson("/api/auth/logout", new { user.RefreshToken });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Refresh(user.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Refresh(otherSession.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Logout_WithoutBody_KeepsRefreshTokens()
    {
        var user = await api.CreateUserAsync();

        Assert.Equal(HttpStatusCode.NoContent, (await user.Client.PostAsync("/api/auth/logout", null)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Refresh(user.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Logout_WithRefreshTokenOfAnotherUser_LeavesItAlone()
    {
        var user = await api.CreateUserAsync();
        var other = await api.CreateUserAsync();

        await user.Client.PostJson("/api/auth/logout", new { other.RefreshToken });

        Assert.Equal(HttpStatusCode.OK, (await Refresh(other.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Logout_DeletesExpiredRefreshTokensOfUser()
    {
        var user = await api.CreateUserAsync();
        await using (var db = api.CreateDbContext())
        {
            db.RefreshToken.Add(new api.Models.RefreshToken
            {
                Id = Guid.NewGuid(), UserId = user.Id, Token = "expired-hash", ExpirationDate = DateTime.UtcNow.AddDays(-1),
            });
            await db.SaveChangesAsync();
        }

        await user.Client.PostJson("/api/auth/logout", new { user.RefreshToken });

        await using var check = api.CreateDbContext();
        Assert.False(await check.RefreshToken.AnyAsync(r => r.UserId == user.Id));
    }

    [Fact]
    public async Task Logout_OnlyRevokesTheAccessTokenUsed()
    {
        var user = await api.CreateUserAsync();
        var otherSession = await (await api.CreateClient().PostJson("/api/auth/login",
            new { user.Email, user.Password })).ReadData<AuthResponseDto>();

        await user.Client.PostAsync("/api/auth/logout", null);

        Assert.Equal(HttpStatusCode.OK, (await api.GetWithToken("/api/account", otherSession.AccessToken)).StatusCode);
    }

    [Fact]
    public async Task Logout_TwiceWithSameToken_SecondIs401()
    {
        var user = await api.CreateUserAsync();
        await user.Client.PostAsync("/api/auth/logout", null);

        var second = await user.Client.PostAsync("/api/auth/logout", null);

        Assert.Equal(HttpStatusCode.Unauthorized, second.StatusCode);
    }

    [Fact]
    public async Task Logout_DoesNotAffectOtherUsers()
    {
        var user = await api.CreateUserAsync();
        var other = await api.CreateUserAsync();

        await user.Client.PostAsync("/api/auth/logout", null);

        Assert.Equal(HttpStatusCode.OK, (await other.Client.GetAsync("/api/account")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Refresh(other.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Logout_WithoutToken_Returns401()
    {
        var response = await api.CreateClient().PostAsync("/api/auth/logout", null);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Login_AfterLogout_IssuesWorkingTokens()
    {
        var user = await api.CreateUserAsync();
        await user.Client.PostAsync("/api/auth/logout", null);

        var auth = await (await api.CreateClient().PostJson("/api/auth/login",
            new { user.Email, user.Password })).ReadData<AuthResponseDto>();

        Assert.Equal(HttpStatusCode.OK, (await api.GetWithToken("/api/account", auth.AccessToken)).StatusCode);
    }
}
