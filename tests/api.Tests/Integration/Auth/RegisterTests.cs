using System.Net;
using api.DTOs;
using api.Services;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace api.Tests.Integration.Auth;

[Collection(ApiCollection.Name)]
public class RegisterTests(ApiFactory api)
{
    private static string NewEmail() => $"reg-{Guid.NewGuid():N}@test.local";

    private Task<HttpResponseMessage> Register(object body) => api.CreateClient().PostJson("/api/auth/register", body);

    [Fact]
    public async Task Register_ValidData_ReturnsTokensAndUsableAccessToken()
    {
        var email = NewEmail();
        var response = await Register(new { Name = "  Ana  ", Email = email, Password = "Password-123!" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var auth = await response.ReadData<AuthResponseDto>();
        Assert.False(string.IsNullOrEmpty(auth.AccessToken));
        Assert.False(string.IsNullOrEmpty(auth.RefreshToken));
        Assert.Equal("Ana", auth.User.Name);
        Assert.Equal(email, auth.User.Email);

        var me = await api.GetWithToken("/api/account", auth.AccessToken);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    [Fact]
    public async Task Register_ValidData_StoresHashedPasswordAndLowercasedEmail()
    {
        var email = NewEmail();
        var response = await Register(new { Name = "Ana", Email = email.ToUpperInvariant(), Password = "Password-123!" });
        var auth = await response.ReadData<AuthResponseDto>();

        await using var db = api.CreateDbContext();
        var user = await db.Users.SingleAsync(u => u.Id == auth.User.Id);
        Assert.Equal(email, user.Email);
        Assert.NotEqual("Password-123!", user.Password);
        Assert.DoesNotContain("Password-123!", user.Password);
    }

    [Fact]
    public async Task Register_DuplicateEmailWithDifferentCase_Returns400()
    {
        var email = NewEmail();
        (await Register(new { Name = "Ana", Email = email, Password = "Password-123!" })).EnsureSuccessStatusCode();

        var response = await Register(new { Name = "Otra", Email = email.ToUpperInvariant(), Password = "Password-456!" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.ReadApi<AuthResponseDto>();
        Assert.False(body.Success);
        Assert.Equal(AuthService.RegistrationFailedMessage, body.Message);
        Assert.DoesNotContain(email, body.Message, StringComparison.OrdinalIgnoreCase);
        await using var db = api.CreateDbContext();
        Assert.Equal(1, await db.Users.CountAsync(u => u.Email == email));
    }

    [Fact]
    public async Task Register_DuplicateEmailWithSurroundingSpaces_Returns400()
    {
        var email = NewEmail();
        (await Register(new { Name = "Ana", Email = email, Password = "Password-123!" })).EnsureSuccessStatusCode();

        var response = await Register(new { Name = "Ana", Email = $"  {email}  ", Password = "Password-123!" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    public static TheoryData<string, string, string> InvalidData => new()
    {
        { "A", "valid@test.local", "Password-123!" },                     // name too short
        { "   ", "valid@test.local", "Password-123!" },                   // blank name
        { new string('n', 101), "valid@test.local", "Password-123!" },    // name too long
        { "Ana", "not-an-email", "Password-123!" },                       // invalid email
        { "Ana", "", "Password-123!" },                                   // empty email
        { "Ana", new string('e', 96) + "@t.io", "Password-123!" },        // email too long
        { "Ana", "valid@test.local", "short1!" },                         // password < 8
        { "Ana", "valid@test.local", new string('p', 101) },              // password too long
    };

    [Theory]
    [MemberData(nameof(InvalidData))]
    public async Task Register_InvalidDto_Returns400WithoutCreatingUser(string name, string email, string password)
    {
        var unique = email.Replace("valid@", $"valid-{Guid.NewGuid():N}@");
        var response = await Register(new { Name = name, Email = unique, Password = password });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.False(await db.Users.AnyAsync(u => u.Email == unique.Trim().ToLower()));
    }

    [Fact]
    public async Task Register_MissingFields_Returns400()
    {
        var response = await Register(new { Email = NewEmail() });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Register_StoresOnlyHashOfRefreshToken()
    {
        var response = await Register(new { Name = "Ana", Email = NewEmail(), Password = "Password-123!" });
        var auth = await response.ReadData<AuthResponseDto>();

        await using var db = api.CreateDbContext();
        var stored = await db.RefreshToken.SingleAsync(r => r.UserId == auth.User.Id);
        Assert.NotEqual(auth.RefreshToken, stored.Token);
        Assert.Equal(TestHash.Sha256Hex(auth.RefreshToken), stored.Token);
        Assert.InRange(stored.ExpirationDate, DateTime.UtcNow.AddDays(29), DateTime.UtcNow.AddDays(31));
    }
}
