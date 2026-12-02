using System.Net;
using api.DTOs;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace api.Tests.Integration.Auth;

[Collection(ApiCollection.Name)]
public class RefreshTests(ApiFactory api)
{
    private Task<HttpResponseMessage> Refresh(string refreshToken) =>
        api.CreateClient().PostJson("/api/auth/refresh", new { RefreshToken = refreshToken });

    [Fact]
    public async Task Refresh_ValidToken_ReturnsNewWorkingTokens()
    {
        var user = await api.CreateUserAsync();

        var response = await Refresh(user.RefreshToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var auth = await response.ReadData<AuthResponseDto>();
        Assert.Equal(user.Id, auth.User.Id);
        Assert.NotEqual(user.RefreshToken, auth.RefreshToken);
        Assert.NotEqual(user.AccessToken, auth.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await api.GetWithToken("/api/account", auth.AccessToken)).StatusCode);
    }

    [Fact]
    public async Task Refresh_RotatedToken_OldOneIsRejected()
    {
        var user = await api.CreateUserAsync();
        var first = await (await Refresh(user.RefreshToken)).ReadData<AuthResponseDto>();

        var reuse = await Refresh(user.RefreshToken);

        Assert.Equal(HttpStatusCode.BadRequest, reuse.StatusCode);
        Assert.Equal("Invalid or expired refresh token.", (await reuse.ReadApi<AuthResponseDto>()).Message);
        // The rotated token keeps working.
        Assert.Equal(HttpStatusCode.OK, (await Refresh(first.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Refresh_RotatedToken_ReplacesStoredRow()
    {
        var user = await api.CreateUserAsync();
        var next = await (await Refresh(user.RefreshToken)).ReadData<AuthResponseDto>();

        await using var db = api.CreateDbContext();
        var hashes = await db.RefreshToken.Where(r => r.UserId == user.Id).Select(r => r.Token).ToListAsync();
        Assert.Equal([TestHash.Sha256Hex(next.RefreshToken)], hashes);
    }

    [Fact]
    public async Task Refresh_UnknownToken_Returns400()
    {
        var response = await Refresh(Convert.ToBase64String(Guid.NewGuid().ToByteArray()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False((await response.ReadApi<AuthResponseDto>()).Success);
    }

    [Fact]
    public async Task Refresh_ExpiredToken_Returns400()
    {
        var user = await api.CreateUserAsync();
        await using (var db = api.CreateDbContext())
        {
            await db.RefreshToken.Where(r => r.UserId == user.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.ExpirationDate, DateTime.UtcNow.AddMinutes(-1)));
        }

        var response = await Refresh(user.RefreshToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Refresh_StoredHashUsedAsToken_IsRejected()
    {
        // A leaked table row must not work as a refresh token.
        var user = await api.CreateUserAsync();
        await using var db = api.CreateDbContext();
        var hash = await db.RefreshToken.Where(r => r.UserId == user.Id).Select(r => r.Token).SingleAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await Refresh(hash)).StatusCode);
    }

    [Fact]
    public async Task Refresh_EmptyToken_Returns400()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await Refresh("")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await api.CreateClient().PostJson("/api/auth/refresh", new { })).StatusCode);
    }

    [Fact]
    public async Task Refresh_MultipleSessions_AreIndependent()
    {
        var user = await api.CreateUserAsync();
        var second = await (await api.CreateClient().PostJson("/api/auth/login",
            new { user.Email, user.Password })).ReadData<AuthResponseDto>();

        Assert.Equal(HttpStatusCode.OK, (await Refresh(user.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Refresh(second.RefreshToken)).StatusCode);
    }
}
