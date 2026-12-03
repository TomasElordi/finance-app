using System.Net;
using api.Tests.Integration.Infrastructure;
using api.Tests.Integration.OAuth;
using Microsoft.EntityFrameworkCore;

namespace api.Tests.Integration.Auth;

// Password guesses sent in parallel used to all pass the lockout check before the first
// failure was recorded. The lockout allows 5 failures per email in 15 minutes, however
// the guesses arrive: a 400 (or "incorrect" page) means the password was checked.
// When many guesses land at once, all of them may be refused (each sees the others
// recorded), so the bound checked is "at most 5", not "exactly 5".
[Collection(ApiCollection.Name)]
public class ConcurrentLoginTests(ApiFactory api)
{
    private const int MaxFailures = 5;

    private Task<HttpResponseMessage> Login(string email, string password) =>
        api.CreateClient().PostJson("/api/auth/login", new { Email = email, Password = password });

    [Fact]
    public async Task Login_ManyWrongPasswordsInParallel_ChecksAtMostFive()
    {
        for (var round = 0; round < 3; round++)
        {
            var user = await api.CreateUserAsync();

            var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => Login(user.Email, $"Wrong-password-{i}")));

            var checkedInParallel = responses.Count(r => r.StatusCode == HttpStatusCode.BadRequest);
            Assert.InRange(checkedInParallel, 0, MaxFailures);
            Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.BadRequest),
                r => Assert.Equal((HttpStatusCode)429, r.StatusCode));

            // Guessing one at a time afterwards uses up exactly what is left of the 5, then
            // the email is locked, even with the right password.
            var checkedAfter = 0;
            while ((await Login(user.Email, "Wrong-password-x")).StatusCode == HttpStatusCode.BadRequest)
                checkedAfter++;
            Assert.Equal(MaxFailures, checkedInParallel + checkedAfter);
            Assert.Equal((HttpStatusCode)429, (await Login(user.Email, user.Password)).StatusCode);
        }
    }

    [Fact]
    public async Task Login_UnknownEmailInParallel_ChecksAtMostFive()
    {
        var email = $"nobody-{Guid.NewGuid():N}@test.local";

        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => Login(email, $"Wrong-password-{i}")));

        Assert.InRange(responses.Count(r => r.StatusCode == HttpStatusCode.BadRequest), 0, MaxFailures);
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.BadRequest),
            r => Assert.Equal((HttpStatusCode)429, r.StatusCode));
    }

    // The OAuth login page (MCP clients) goes through the same check.
    [Fact]
    public async Task AuthorizeSubmit_ManyWrongPasswordsInParallel_ChecksAtMostFive()
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(i =>
            api.PostAuthorize(OAuthFlow.AuthorizeParams(client), user.Email, $"Wrong-password-{i}")));

        var pages = await Task.WhenAll(responses.Select(async r => System.Net.WebUtility.HtmlDecode(await r.Content.ReadAsStringAsync())));
        Assert.InRange(pages.Count(p => p.Contains("Email o contraseña incorrectos.")), 0, MaxFailures);
        Assert.All(pages.Where(p => !p.Contains("Email o contraseña incorrectos.")),
            p => Assert.Contains("Demasiados intentos fallidos", p));
    }

    // Both doors share the same counter, also when used at the same time.
    [Fact]
    public async Task WebAndOAuthLogin_WrongPasswordsInParallel_ShareTheFiveChecks()
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync();

        var web = Task.WhenAll(Enumerable.Range(0, 10).Select(i => Login(user.Email, $"Wrong-password-{i}")));
        var oauth = Task.WhenAll(Enumerable.Range(0, 10).Select(i =>
            api.PostAuthorize(OAuthFlow.AuthorizeParams(client), user.Email, $"Wrong-password-{i}")));
        await Task.WhenAll(web, oauth);

        var pages = await Task.WhenAll(oauth.Result.Select(async r => System.Net.WebUtility.HtmlDecode(await r.Content.ReadAsStringAsync())));
        var checkedPasswords = web.Result.Count(r => r.StatusCode == HttpStatusCode.BadRequest)
            + pages.Count(p => p.Contains("Email o contraseña incorrectos."));
        Assert.InRange(checkedPasswords, 0, MaxFailures);
    }

    // Attempts rejected by the lockout don't count as failures, so hammering a locked
    // email doesn't push the end of the lockout further away.
    [Fact]
    public async Task Login_AttemptsWhileLocked_DoNotExtendTheLockout()
    {
        var user = await api.CreateUserAsync();
        for (var i = 0; i < MaxFailures; i++)
            Assert.Equal(HttpStatusCode.BadRequest, (await Login(user.Email, $"Wrong-password-{i}")).StatusCode);

        var locked = await Task.WhenAll(Enumerable.Range(0, 10).Select(i => Login(user.Email, $"Wrong-password-{i}")));

        Assert.All(locked, r => Assert.Equal((HttpStatusCode)429, r.StatusCode));
        await using var db = api.CreateDbContext();
        Assert.Equal(MaxFailures, await db.LoginFailures.CountAsync(f => f.Email == user.Email.ToLowerInvariant()));
    }

    // A successful login still clears the failures, as before.
    [Fact]
    public async Task Login_CorrectPasswordAfterFewFailures_ClearsThem()
    {
        var user = await api.CreateUserAsync();
        await Task.WhenAll(Enumerable.Range(0, 3).Select(i => Login(user.Email, $"Wrong-password-{i}")));

        Assert.Equal(HttpStatusCode.OK, (await Login(user.Email, user.Password)).StatusCode);

        await using var db = api.CreateDbContext();
        Assert.False(await db.LoginFailures.AnyAsync(f => f.Email == user.Email.ToLowerInvariant()));
    }
}
