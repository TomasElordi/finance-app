using System.Net;
using System.Net.Http.Json;
using api.Infrastructure;
using api.Services;
using api.Tests.Integration.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace api.Tests.Integration.Security;

// The limits counted in the database hold across Lambda instances. Each host built here
// stands for one instance: its own in-memory limiter, the same database.
[Collection(ApiCollection.Name)]
public class DurableRateLimitTests(ApiFactory api)
{
    private WebApplicationFactory<Program> Instance(string? forwardSecret = null) =>
        api.WithWebHostBuilder(b =>
        {
            b.UseSetting("RateLimiting:Enabled", "true");
            if (forwardSecret is not null) b.UseSetting("ClientIp:ForwardSecret", forwardSecret);
        });

    private static Task<HttpResponseMessage> Register(HttpClient client, string? email = null) =>
        client.PostJson("/api/auth/register", new
        {
            Name = "Ana",
            Email = email ?? $"limit-{Guid.NewGuid():N}@test.local",
            Password = "Password-123!"
        });

    [Fact]
    public async Task Register_LimitPerAddress_HoldsAcrossInstances()
    {
        using var first = Instance();
        using var second = Instance();
        var address = ClientAddressExtensions.NewAddress();

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await Register(first.CreateClient().FromAddress(address))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Register(second.CreateClient().FromAddress(address))).StatusCode);
        }

        var refused = await Register(first.CreateClient().FromAddress(address));
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal(RateLimiting.TooManyMessage, (await refused.ReadApi<object>()).Message);
        Assert.NotNull(refused.Headers.RetryAfter);
        Assert.Equal(HttpStatusCode.OK, (await Register(first.CreateClient().FromAddress(ClientAddressExtensions.NewAddress()))).StatusCode);
    }

    [Fact]
    public async Task Register_WithoutForwardSecret_HasNoPerAddressLimit()
    {
        // Without the secret every web visitor would share the frontend's address, so the
        // per-address limit stays off (only the in-memory one, per instance, applies).
        using var first = Instance(forwardSecret: "");
        using var second = Instance(forwardSecret: "");

        for (var i = 0; i < 6; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await Register(first.CreateClient())).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Register(second.CreateClient())).StatusCode);
        }
    }

    [Fact]
    public async Task Register_ThreeTakenEmailsFromOneAddress_BlocksThatAddress()
    {
        using var instance = Instance();
        var existing = await api.CreateUserAsync();
        var address = ClientAddressExtensions.NewAddress();

        for (var i = 0; i < 3; i++)
        {
            var taken = await Register(instance.CreateClient().FromAddress(address), existing.Email);
            Assert.Equal(HttpStatusCode.BadRequest, taken.StatusCode);
            Assert.Equal(AuthService.RegistrationFailedMessage, (await taken.ReadApi<object>()).Message);
        }

        // Even a free email is refused now from that address, so the form can't keep
        // being used to check emails; another address is not affected.
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Register(instance.CreateClient().FromAddress(address))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Register(instance.CreateClient().FromAddress(ClientAddressExtensions.NewAddress()))).StatusCode);
    }

    [Fact]
    public async Task Login_LimitPerAddress_HoldsAcrossInstancesAndEmails()
    {
        using var first = Instance();
        using var second = Instance();
        var address = ClientAddressExtensions.NewAddress();
        Task<HttpResponseMessage> Login(WebApplicationFactory<Program> host) =>
            host.CreateClient().FromAddress(address).PostJson("/api/auth/login",
                new { Email = $"nobody-{Guid.NewGuid():N}@test.local", Password = "Wrong-password-1" });

        for (var i = 0; i < 15; i++)
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await Login(first)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await Login(second)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await Login(first)).StatusCode);
    }

    [Fact]
    public async Task OAuthRegister_LimitPerAddress_HoldsAcrossInstances()
    {
        var address = ClientAddressExtensions.NewAddress();
        async Task<HttpStatusCode> RegisterClient(WebApplicationFactory<Program> host) =>
            (await host.CreateClient().FromAddress(address).PostAsJsonAsync("/oauth/register",
                new { client_name = "x", redirect_uris = new[] { "https://claude.ai/api/mcp/auth_callback" } })).StatusCode;

        using var first = Instance();
        using var second = Instance();
        using var third = Instance();
        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(HttpStatusCode.Created, await RegisterClient(first));
            Assert.Equal(HttpStatusCode.Created, await RegisterClient(second));
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await RegisterClient(third));
    }

    [Fact]
    public async Task Join_LimitPerUser_HoldsAcrossInstancesAndAddresses()
    {
        var user = await api.CreateUserAsync();
        async Task<HttpStatusCode> Join(WebApplicationFactory<Program> host)
        {
            var client = host.CreateClient().FromAddress(ClientAddressExtensions.NewAddress());
            client.DefaultRequestHeaders.Authorization = user.Client.DefaultRequestHeaders.Authorization;
            return (await client.PostJson("/api/shared-groups/join", new { Code = "ZZZZZZZZ" })).StatusCode;
        }

        using var first = Instance();
        using var second = Instance();
        for (var i = 0; i < 10; i++)
        {
            Assert.NotEqual(HttpStatusCode.TooManyRequests, await Join(first));
            Assert.NotEqual(HttpStatusCode.TooManyRequests, await Join(second));
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await Join(first));
        // Another user is not affected.
        var other = await api.CreateUserAsync();
        var otherClient = first.CreateClient();
        otherClient.DefaultRequestHeaders.Authorization = other.Client.DefaultRequestHeaders.Authorization;
        Assert.NotEqual(HttpStatusCode.TooManyRequests,
            (await otherClient.PostJson("/api/shared-groups/join", new { Code = "ZZZZZZZZ" })).StatusCode);
    }
}
