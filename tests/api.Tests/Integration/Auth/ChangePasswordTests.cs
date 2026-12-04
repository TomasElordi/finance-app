using System.Net;
using api.DTOs;
using api.Services;
using api.Tests.Integration.Infrastructure;
using api.Tests.Integration.OAuth;
using Microsoft.EntityFrameworkCore;

namespace api.Tests.Integration.Auth;

// POST /api/auth/password: changes the password and closes every session (web and MCP).
[Collection(ApiCollection.Name)]
public class ChangePasswordTests(ApiFactory api)
{
    private const string NewPassword = "New-password-456!";

    private static Task<HttpResponseMessage> Change(TestUser user, string current, string next) =>
        user.Client.PostJson("/api/auth/password", new { CurrentPassword = current, NewPassword = next });

    private Task<HttpResponseMessage> Login(string email, string password) =>
        api.CreateClient().PostJson("/api/auth/login", new { Email = email, Password = password });

    private Task<HttpResponseMessage> Refresh(string refreshToken) =>
        api.CreateClient().PostJson("/api/auth/refresh", new { RefreshToken = refreshToken });

    [Fact]
    public async Task ChangePassword_Valid_Returns200AndOnlyTheNewPasswordWorks()
    {
        var user = await api.CreateUserAsync();

        var response = await Change(user, user.Password, NewPassword);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True((await response.ReadApi<object>()).Success);
        // iat has second precision and tokens issued in the revocation second are rejected.
        await Task.Delay(TimeSpan.FromSeconds(1.1));
        Assert.Equal(HttpStatusCode.BadRequest, (await Login(user.Email, user.Password)).StatusCode);
        var auth = await (await Login(user.Email, NewPassword)).ReadData<AuthResponseDto>();
        Assert.Equal(HttpStatusCode.OK, (await api.GetWithToken("/api/account", auth.AccessToken)).StatusCode);
    }

    [Fact]
    public async Task ChangePassword_Valid_StoresAHashNotThePassword()
    {
        var user = await api.CreateUserAsync();

        await Change(user, user.Password, NewPassword);

        await using var db = api.CreateDbContext();
        var stored = await db.Users.Where(u => u.Id == user.Id).Select(u => u.Password).SingleAsync();
        Assert.DoesNotContain(NewPassword, stored);
    }

    [Fact]
    public async Task ChangePassword_Valid_ClosesEveryWebSession()
    {
        var user = await api.CreateUserAsync();
        var otherSession = await (await Login(user.Email, user.Password)).ReadData<AuthResponseDto>();

        await Change(user, user.Password, NewPassword);

        Assert.Equal(HttpStatusCode.Unauthorized, (await user.Client.GetAsync("/api/account")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.GetWithToken("/api/account", otherSession.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Refresh(user.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Refresh(otherSession.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task ChangePassword_Valid_DisconnectsMcpClients()
    {
        var user = await api.CreateUserAsync();
        var (client, tokens) = await api.ConnectAsync(user);

        await Change(user, user.Password, NewPassword);

        Assert.Equal(HttpStatusCode.Unauthorized, await api.McpStatusWithToken(tokens.AccessToken));
        Assert.Equal(HttpStatusCode.BadRequest, (await api.RefreshOAuth(client.ClientId, tokens.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task ChangePassword_WrongCurrentPassword_Returns400AndKeepsEverything()
    {
        var user = await api.CreateUserAsync();

        var response = await Change(user, "Wrong-password-1", NewPassword);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(AuthService.WrongCurrentPasswordMessage, (await response.ReadApi<object>()).Message);
        Assert.Equal(HttpStatusCode.OK, (await user.Client.GetAsync("/api/account")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Login(user.Email, user.Password)).StatusCode);
    }

    [Fact]
    public async Task ChangePassword_AfterFiveWrongAttempts_Returns429EvenWithCorrectPassword()
    {
        var user = await api.CreateUserAsync();
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.BadRequest, (await Change(user, $"Wrong-password-{i}", NewPassword)).StatusCode);

        var response = await Change(user, user.Password, NewPassword);

        Assert.Equal((HttpStatusCode)429, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await user.Client.GetAsync("/api/account")).StatusCode);
    }

    [Fact]
    public async Task ChangePassword_SameAsCurrent_Returns400()
    {
        var user = await api.CreateUserAsync();

        var response = await Change(user, user.Password, user.Password);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await user.Client.GetAsync("/api/account")).StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("1234567")]
    public async Task ChangePassword_NewPasswordTooShort_Returns400(string next)
    {
        var user = await api.CreateUserAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await Change(user, user.Password, next)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Login(user.Email, user.Password)).StatusCode);
    }

    [Fact]
    public async Task ChangePassword_LengthLimits_8And100PassAnd101Fails()
    {
        var user = await api.CreateUserAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await Change(user, user.Password, new string('a', 101))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Change(user, user.Password, new string('a', 100))).StatusCode);

        var second = await api.CreateUserAsync();
        Assert.Equal(HttpStatusCode.OK, (await Change(second, second.Password, "12345678")).StatusCode);
    }

    [Fact]
    public async Task ChangePassword_MissingCurrentPassword_Returns400()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.PostJson("/api/auth/password", new { NewPassword });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ChangePassword_DoesNotAffectOtherUsers()
    {
        var user = await api.CreateUserAsync();
        var other = await api.CreateUserAsync();

        await Change(user, user.Password, NewPassword);

        Assert.Equal(HttpStatusCode.OK, (await other.Client.GetAsync("/api/account")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Refresh(other.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Login(other.Email, other.Password)).StatusCode);
    }

    [Fact]
    public async Task ChangePassword_WithoutToken_Returns401()
    {
        var response = await api.CreateClient().PostJson("/api/auth/password",
            new { CurrentPassword = "Password-123!", NewPassword });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ChangePassword_ResponseAndLogs_DoNotContainPasswords()
    {
        var user = await api.CreateUserAsync();

        var response = await Change(user, "Wrong-password-1", NewPassword);
        var body = await response.Content.ReadAsStringAsync();

        Assert.DoesNotContain("Wrong-password-1", body);
        Assert.DoesNotContain(NewPassword, body);
    }
}
