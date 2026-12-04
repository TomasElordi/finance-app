using System.Net;
using api.Tests.Integration.Infrastructure;
using api.Tests.Integration.OAuth;
using Microsoft.EntityFrameworkCore;

namespace api.Tests.Integration.Auth;

// The login throttle counts failures per email and client address: failures from one
// address lock that address out, not the account's owner elsewhere. A higher ceiling per
// email, across all addresses, still stops guessing from many of them.
[Collection(ApiCollection.Name)]
public class LoginPerAddressTests(ApiFactory api)
{
    private Task<HttpResponseMessage> Login(string address, string email, string password) =>
        api.CreateClient().FromAddress(address).PostJson("/api/auth/login", new { Email = email, Password = password });

    private async Task FailFrom(string address, string email, int times)
    {
        for (var i = 0; i < times; i++)
            Assert.Equal(HttpStatusCode.BadRequest, (await Login(address, email, $"Wrong-password-{i}")).StatusCode);
    }

    [Fact]
    public async Task Login_FiveFailuresFromOneAddress_LocksThatAddressOnly()
    {
        var user = await api.CreateUserAsync();
        var attacker = ClientAddressExtensions.NewAddress();
        await FailFrom(attacker, user.Email, 5);

        Assert.Equal((HttpStatusCode)429, (await Login(attacker, user.Email, user.Password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Login(ClientAddressExtensions.NewAddress(), user.Email, user.Password)).StatusCode);
    }

    [Fact]
    public async Task Login_SuccessFromOneAddress_KeepsTheLockOfAnother()
    {
        var user = await api.CreateUserAsync();
        var attacker = ClientAddressExtensions.NewAddress();
        var owner = ClientAddressExtensions.NewAddress();
        await FailFrom(attacker, user.Email, 5);
        await FailFrom(owner, user.Email, 4);

        Assert.Equal(HttpStatusCode.OK, (await Login(owner, user.Email, user.Password)).StatusCode);

        Assert.Equal((HttpStatusCode)429, (await Login(attacker, user.Email, user.Password)).StatusCode);
        await using var db = api.CreateDbContext();
        var key = user.Email.ToLowerInvariant();
        Assert.False(await db.LoginFailures.AnyAsync(f => f.Email == key && f.Address == owner));
        Assert.Equal(5, await db.LoginFailures.CountAsync(f => f.Email == key && f.Address == attacker));
    }

    [Fact]
    public async Task Login_FiftyFailuresFromManyAddresses_LockTheEmailEverywhere()
    {
        var user = await api.CreateUserAsync();
        for (var i = 0; i < 10; i++)
            await FailFrom(ClientAddressExtensions.NewAddress(), user.Email, 5);

        var response = await Login(ClientAddressExtensions.NewAddress(), user.Email, user.Password);

        Assert.Equal((HttpStatusCode)429, response.StatusCode);
    }

    [Fact]
    public async Task Login_ForwardedAddressWithWrongSecret_CountsAgainstTheConnectionAddress()
    {
        var user = await api.CreateUserAsync();
        // Each request claims a new address, but without the secret the API ignores it.
        for (var i = 0; i < 5; i++)
        {
            var client = api.CreateClient().FromAddress(ClientAddressExtensions.NewAddress(), secret: "not-the-secret");
            await client.PostJson("/api/auth/login", new { user.Email, Password = "Wrong-password-1" });
        }

        var response = await api.CreateClient().PostJson("/api/auth/login", new { user.Email, user.Password });

        Assert.Equal((HttpStatusCode)429, response.StatusCode);
    }

    [Fact]
    public async Task AuthorizeSubmit_FailuresFromOneAddress_DoNotLockTheOwnerElsewhere()
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync();
        var attacker = ClientAddressExtensions.NewAddress();
        for (var i = 0; i < 5; i++)
        {
            var http = api.NoRedirectClient().FromAddress(attacker);
            var fields = new Dictionary<string, string>(OAuthFlow.AuthorizeParams(client))
            {
                ["action"] = "login", ["email"] = user.Email, ["password"] = "Wrong-password-1"
            };
            await http.PostAsync("/oauth/authorize", new FormUrlEncodedContent(fields));
        }

        Assert.Equal((HttpStatusCode)429, (await Login(attacker, user.Email, user.Password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Login(ClientAddressExtensions.NewAddress(), user.Email, user.Password)).StatusCode);
    }
}
