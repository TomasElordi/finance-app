using System.Net;
using api.DTOs;
using api.Services;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace api.Tests.Integration.Auth;

[Collection(ApiCollection.Name)]
public class LoginTests(ApiFactory api)
{
    private Task<HttpResponseMessage> Login(string email, string password) =>
        api.CreateClient().PostJson("/api/auth/login", new { Email = email, Password = password });

    [Fact]
    public async Task Login_ValidCredentials_ReturnsWorkingTokens()
    {
        var user = await api.CreateUserAsync("Ana");

        var response = await Login(user.Email, user.Password);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var auth = await response.ReadData<AuthResponseDto>();
        Assert.Equal(user.Id, auth.User.Id);
        Assert.Equal("Ana", auth.User.Name);
        Assert.NotEqual(user.AccessToken, auth.AccessToken);
        Assert.NotEqual(user.RefreshToken, auth.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, (await api.GetWithToken("/api/account", auth.AccessToken)).StatusCode);
    }

    [Fact]
    public async Task Login_EmailInDifferentCaseAndSpaces_Succeeds()
    {
        var user = await api.CreateUserAsync();

        var response = await Login($" {user.Email.ToUpperInvariant()} ", user.Password);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Login_WrongPassword_Returns400WithGenericMessage()
    {
        var user = await api.CreateUserAsync();

        var response = await Login(user.Email, "Wrong-password-1");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.ReadApi<AuthResponseDto>();
        Assert.False(body.Success);
        Assert.Null(body.Data);
        Assert.Equal(AuthService.InvalidCredentialsMessage, body.Message);
    }

    [Fact]
    public async Task Login_UnknownEmail_ReturnsSameResponseAsWrongPassword()
    {
        var user = await api.CreateUserAsync();

        var wrongPassword = await Login(user.Email, "Wrong-password-1");
        var unknownEmail = await Login($"nobody-{Guid.NewGuid():N}@test.local", "Wrong-password-1");

        Assert.Equal(wrongPassword.StatusCode, unknownEmail.StatusCode);
        Assert.Equal(await wrongPassword.Content.ReadAsStringAsync(), await unknownEmail.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Login_InvalidDto_Returns400()
    {
        var response = await api.CreateClient().PostJson("/api/auth/login", new { Email = "not-an-email" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Login_AfterFiveFailures_Returns429EvenWithCorrectPassword()
    {
        var user = await api.CreateUserAsync();
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.BadRequest, (await Login(user.Email, $"Wrong-password-{i}")).StatusCode);

        var response = await Login(user.Email, user.Password);

        Assert.Equal((HttpStatusCode)429, response.StatusCode);
        var body = await response.ReadApi<AuthResponseDto>();
        Assert.False(body.Success);
        Assert.Null(body.Data);
    }

    [Fact]
    public async Task Login_FailuresWithDifferentEmailCase_CountTowardsSameLockout()
    {
        var user = await api.CreateUserAsync();
        for (var i = 0; i < 5; i++)
        {
            var variant = i % 2 == 0 ? user.Email.ToUpperInvariant() : $" {user.Email} ";
            await Login(variant, "Wrong-password-1");
        }

        var response = await Login(user.Email, user.Password);

        Assert.Equal((HttpStatusCode)429, response.StatusCode);
    }

    [Fact]
    public async Task Login_UnknownEmailAfterFiveFailures_Returns429()
    {
        var email = $"nobody-{Guid.NewGuid():N}@test.local";
        for (var i = 0; i < 5; i++)
            await Login(email, "Wrong-password-1");

        Assert.Equal((HttpStatusCode)429, (await Login(email, "Wrong-password-1")).StatusCode);
    }

    [Fact]
    public async Task Login_FourFailuresThenSuccess_ResetsTheCounter()
    {
        var user = await api.CreateUserAsync();
        for (var i = 0; i < 4; i++)
            await Login(user.Email, "Wrong-password-1");
        Assert.Equal(HttpStatusCode.OK, (await Login(user.Email, user.Password)).StatusCode);

        for (var i = 0; i < 4; i++)
            await Login(user.Email, "Wrong-password-1");

        Assert.Equal(HttpStatusCode.OK, (await Login(user.Email, user.Password)).StatusCode);
    }

    [Fact]
    public async Task Login_LockoutOfOneEmail_DoesNotAffectOtherUsers()
    {
        var locked = await api.CreateUserAsync();
        var other = await api.CreateUserAsync();
        for (var i = 0; i < 5; i++)
            await Login(locked.Email, "Wrong-password-1");

        Assert.Equal(HttpStatusCode.OK, (await Login(other.Email, other.Password)).StatusCode);
    }

    [Fact]
    public async Task Login_FailuresOlderThanWindow_DoNotLock()
    {
        var user = await api.CreateUserAsync();
        for (var i = 0; i < 5; i++)
            await Login(user.Email, "Wrong-password-1");

        // Age the failures past the 15-minute window.
        await using (var db = api.CreateDbContext())
        {
            var key = user.Email.ToLowerInvariant();
            await db.LoginFailures.Where(f => f.Email == key)
                .ExecuteUpdateAsync(s => s.SetProperty(f => f.CreatedAt, DateTime.UtcNow.AddMinutes(-16)));
        }

        Assert.Equal(HttpStatusCode.OK, (await Login(user.Email, user.Password)).StatusCode);
    }

    [Fact]
    public async Task Login_Failure_StoresNormalizedEmailInThrottleTable()
    {
        var email = $"Mixed-{Guid.NewGuid():N}@Test.Local";
        await Login($"  {email}  ", "Wrong-password-1");

        await using var db = api.CreateDbContext();
        var key = email.ToLowerInvariant();
        Assert.Equal(1, await db.LoginFailures.CountAsync(f => f.Email == key));
    }
}
