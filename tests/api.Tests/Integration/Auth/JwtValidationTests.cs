using System.Net;
using api.Tests.Integration.Infrastructure;

namespace api.Tests.Integration.Auth;

// The JWT bearer pipeline in Program.cs: signature, issuer, audience, lifetime and the
// OnTokenValidated checks (jti and user id required, revocation list).
[Collection(ApiCollection.Name)]
public class JwtValidationTests(ApiFactory api)
{
    private Task<HttpResponseMessage> CallWith(string token) => api.GetWithToken("/api/account", token);

    [Fact]
    public async Task Request_HandBuiltValidToken_IsAccepted()
    {
        // Sanity check for the helper: every rejection below changes exactly one thing.
        var user = await api.CreateUserAsync();
        Assert.Equal(HttpStatusCode.OK, (await CallWith(TestJwt.Create(user.Id))).StatusCode);
    }

    [Fact]
    public async Task Request_TokenWithoutJti_Returns401()
    {
        var user = await api.CreateUserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await CallWith(TestJwt.Create(user.Id, includeJti: false))).StatusCode);
    }

    [Fact]
    public async Task Request_TokenWithoutUserId_Returns401()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await CallWith(TestJwt.Create(userId: null))).StatusCode);
    }

    [Fact]
    public async Task Request_TokenSignedWithAnotherKey_Returns401()
    {
        var user = await api.CreateUserAsync();
        var token = TestJwt.Create(user.Id, key: "some-other-signing-key-0123456789abcdefghijkl");
        Assert.Equal(HttpStatusCode.Unauthorized, (await CallWith(token)).StatusCode);
    }

    [Fact]
    public async Task Request_UnsignedToken_Returns401()
    {
        var user = await api.CreateUserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await CallWith(TestJwt.CreateUnsigned(user.Id))).StatusCode);
    }

    [Fact]
    public async Task Request_ExpiredToken_Returns401()
    {
        var user = await api.CreateUserAsync();
        // Well past the default 5-minute clock skew.
        var token = TestJwt.Create(user.Id, expires: DateTime.UtcNow.AddHours(-1));
        Assert.Equal(HttpStatusCode.Unauthorized, (await CallWith(token)).StatusCode);
    }

    [Fact]
    public async Task Request_TokenFromAnotherIssuer_Returns401()
    {
        var user = await api.CreateUserAsync();
        var token = TestJwt.Create(user.Id, issuer: "https://evil.example");
        Assert.Equal(HttpStatusCode.Unauthorized, (await CallWith(token)).StatusCode);
    }

    [Fact]
    public async Task Request_TokenForAnotherAudience_Returns401()
    {
        var user = await api.CreateUserAsync();
        var token = TestJwt.Create(user.Id, audience: "another-api");
        Assert.Equal(HttpStatusCode.Unauthorized, (await CallWith(token)).StatusCode);
    }

    [Theory]
    [InlineData("not-a-jwt")]
    [InlineData("a.b.c")]
    [InlineData("")]
    public async Task Request_MalformedToken_Returns401(string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/account");
        request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {token}");
        var response = await api.CreateClient().SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Request_TamperedPayload_Returns401()
    {
        // Swap the payload for another user's while keeping the original signature.
        var victim = await api.CreateUserAsync();
        var attacker = await api.CreateUserAsync();
        var a = attacker.AccessToken.Split('.');
        var v = victim.AccessToken.Split('.');
        var forged = $"{a[0]}.{v[1]}.{a[2]}";
        Assert.Equal(HttpStatusCode.Unauthorized, (await CallWith(forged)).StatusCode);
    }

    [Fact]
    public async Task Request_RestEndpointWithoutToken_Returns401WithoutResourceMetadata()
    {
        var response = await api.CreateClient().GetAsync("/api/account");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain("resource_metadata", response.Headers.WwwAuthenticate.ToString());
    }
}
