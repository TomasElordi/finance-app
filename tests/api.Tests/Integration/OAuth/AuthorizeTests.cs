using System.Net;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace api.Tests.Integration.OAuth;

// The login page on /oauth/authorize (GET shows it, POST logs in and redirects with a code).
[Collection(ApiCollection.Name)]
public class AuthorizeTests(ApiFactory api)
{
    // The page HTML-encodes text (e.g. "ñ" as "&#241;"), so compare decoded text.
    private static async Task<string> ReadText(HttpResponseMessage response) =>
        System.Net.WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

    [Fact]
    public async Task AuthorizeGet_ValidRequest_ShowsLoginPageWithSecurityHeaders()
    {
        var client = await api.RegisterClientAsync(name: "Claude Desktop");

        var response = await api.GetAuthorize(OAuthFlow.AuthorizeParams(client));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Contains("frame-ancestors 'none'", response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Claude Desktop", html);
        Assert.Contains("claude.ai", html); // where the user will be sent back
        Assert.Contains($"name=\"client_id\" value=\"{client.ClientId}\"", html);
        Assert.Contains($"name=\"code_challenge\" value=\"{OAuthFlow.Challenge}\"", html);
    }

    [Fact]
    public async Task AuthorizeGet_HtmlInClientNameAndState_IsEncoded()
    {
        var client = await api.RegisterClientAsync(name: "<script>alert(1)</script>");
        var query = OAuthFlow.AuthorizeParams(client, state: "\"><img src=x onerror=alert(1)>");

        var html = await (await api.GetAuthorize(query)).Content.ReadAsStringAsync();

        Assert.DoesNotContain("<script>alert(1)</script>", html);
        Assert.DoesNotContain("<img src=x", html);
        Assert.Contains("&lt;script&gt;", html);
    }

    [Fact]
    public async Task AuthorizeGet_UnknownClient_Returns400ErrorPage()
    {
        var client = new RegisteredClient("does-not-exist", null, OAuthFlow.RedirectUri);

        var response = await api.GetAuthorize(OAuthFlow.AuthorizeParams(client));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Unknown client.", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task AuthorizeGet_UnregisteredRedirectUri_Returns400WithoutRedirecting()
    {
        var client = await api.RegisterClientAsync();

        var response = await api.GetAuthorize(OAuthFlow.AuthorizeParams(client, redirectUri: "https://claude.ai/other"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Theory]
    [InlineData("response_type", "token")]
    [InlineData("response_type", null)]
    [InlineData("code_challenge", null)]
    [InlineData("code_challenge", "")]
    [InlineData("code_challenge_method", "plain")]
    [InlineData("code_challenge_method", null)]
    [InlineData("client_id", null)]
    [InlineData("redirect_uri", null)]
    public async Task AuthorizeGet_InvalidParameter_Returns400(string name, string? value)
    {
        var client = await api.RegisterClientAsync();
        var query = OAuthFlow.AuthorizeParams(client);
        if (value is null) query.Remove(name); else query[name] = value;

        var response = await api.GetAuthorize(query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AuthorizeSubmit_ValidCredentials_RedirectsWithCodeStateAndIss()
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync();

        var response = await api.PostAuthorize(OAuthFlow.AuthorizeParams(client, state: "st@te&x=1"), user.Email, user.Password);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!;
        Assert.StartsWith(OAuthFlow.RedirectUri + "?", location.ToString());
        var query = OAuthFlow.RedirectQuery(response);
        Assert.False(string.IsNullOrEmpty(query["code"]));
        Assert.Equal("st@te&x=1", query["state"]);
        Assert.Equal("http://localhost", query["iss"]);
    }

    [Fact]
    public async Task AuthorizeSubmit_ValidCredentials_StoresOnlyHashOfCodeBoundToRequest()
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync();

        var code = await api.GetCodeAsync(client, user);

        await using var db = api.CreateDbContext();
        var stored = await db.OAuthAuthorizationCodes.Include(c => c.Client).SingleAsync(c => c.UserId == user.Id);
        Assert.Equal(TestHash.Sha256Hex(code), stored.CodeHash);
        Assert.Equal(client.ClientId, stored.Client.ClientId);
        Assert.Equal(OAuthFlow.RedirectUri, stored.RedirectUri);
        Assert.Equal(OAuthFlow.Challenge, stored.CodeChallenge);
        Assert.InRange(stored.ExpiresAt, DateTime.UtcNow.AddMinutes(4), DateTime.UtcNow.AddMinutes(6));
    }

    [Fact]
    public async Task AuthorizeSubmit_EmailInDifferentCase_Succeeds()
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync();

        var response = await api.PostAuthorize(OAuthFlow.AuthorizeParams(client), user.Email.ToUpperInvariant(), user.Password);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    [Fact]
    public async Task AuthorizeSubmit_WrongPassword_ShowsLoginPageWithErrorAndNoCode()
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync();

        var response = await api.PostAuthorize(OAuthFlow.AuthorizeParams(client), user.Email, "Wrong-password-1");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(response.Headers.Location);
        var html = await ReadText(response);
        Assert.Contains("Email o contraseña incorrectos.", html);
        Assert.Contains($"value=\"{user.Email}\"", html); // email kept, password not
        Assert.DoesNotContain("Wrong-password-1", html);
        await using var db = api.CreateDbContext();
        Assert.False(await db.OAuthAuthorizationCodes.AnyAsync(c => c.UserId == user.Id));
    }

    [Fact]
    public async Task AuthorizeSubmit_UnknownEmail_ShowsSameErrorAsWrongPassword()
    {
        var client = await api.RegisterClientAsync();

        var response = await api.PostAuthorize(OAuthFlow.AuthorizeParams(client), $"nobody-{Guid.NewGuid():N}@test.local", "Wrong-password-1");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Email o contraseña incorrectos.", await ReadText(response));
    }

    [Theory]
    [InlineData(null, "Password-123!")]
    [InlineData("  ", "Password-123!")]
    [InlineData("someone@test.local", null)]
    [InlineData("someone@test.local", "")]
    public async Task AuthorizeSubmit_MissingCredentials_ShowsLoginError(string? email, string? password)
    {
        var client = await api.RegisterClientAsync();

        var response = await api.PostAuthorize(OAuthFlow.AuthorizeParams(client), email, password);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Email o contraseña incorrectos.", await ReadText(response));
    }

    [Fact]
    public async Task AuthorizeSubmit_LockedEmail_ShowsLockoutMessageEvenWithCorrectPassword()
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync();
        for (var i = 0; i < 5; i++)
            await api.CreateClient().PostJson("/api/auth/login", new { user.Email, Password = "Wrong-password-1" });

        var response = await api.PostAuthorize(OAuthFlow.AuthorizeParams(client), user.Email, user.Password);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Contains("Demasiados intentos fallidos", await ReadText(response));
    }

    [Fact]
    public async Task AuthorizeSubmit_FailuresOnLoginPage_CountTowardsWebLockout()
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync();
        for (var i = 0; i < 5; i++)
            await api.PostAuthorize(OAuthFlow.AuthorizeParams(client), user.Email, "Wrong-password-1");

        var response = await api.CreateClient().PostJson("/api/auth/login", new { user.Email, user.Password });

        Assert.Equal((HttpStatusCode)429, response.StatusCode);
    }

    [Fact]
    public async Task AuthorizeSubmit_Cancel_RedirectsWithAccessDeniedAndNoCode()
    {
        var client = await api.RegisterClientAsync();

        var response = await api.PostAuthorize(OAuthFlow.AuthorizeParams(client), null, null, action: "cancel");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var query = OAuthFlow.RedirectQuery(response);
        Assert.Equal("access_denied", query["error"]);
        Assert.Equal("xyz", query["state"]);
        Assert.Equal("http://localhost", query["iss"]);
        Assert.False(query.ContainsKey("code"));
    }

    [Fact]
    public async Task AuthorizeSubmit_TamperedRedirectUri_Returns400WithoutRedirecting()
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync();
        var form = OAuthFlow.AuthorizeParams(client, redirectUri: "https://evil.example/steal");

        var response = await api.PostAuthorize(form, user.Email, user.Password);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(response.Headers.Location);
        await using var db = api.CreateDbContext();
        Assert.False(await db.OAuthAuthorizationCodes.AnyAsync(c => c.UserId == user.Id));
    }

    [Fact]
    public async Task AuthorizeSubmit_CancelWithTamperedRedirectUri_DoesNotRedirect()
    {
        var client = await api.RegisterClientAsync();
        var form = OAuthFlow.AuthorizeParams(client, redirectUri: "https://evil.example/steal");

        var response = await api.PostAuthorize(form, null, null, action: "cancel");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task AuthorizeSubmit_PlainPkce_Returns400()
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync();
        var form = OAuthFlow.AuthorizeParams(client);
        form["code_challenge_method"] = "plain";

        var response = await api.PostAuthorize(form, user.Email, user.Password);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
