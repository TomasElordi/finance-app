using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using api.Services;
using Microsoft.Extensions.Configuration;

namespace api.Tests.Unit;

// Input validation in OAuthService that runs before the database is touched, so the
// service is built without one. The redirect URI and base64url helpers are private; they
// are reached by reflection because they guard who can receive authorization codes.
public class OAuthServiceValidationTests
{
    private static OAuthService CreateService(string? allowedHosts = null)
    {
        var settings = new Dictionary<string, string?>();
        if (allowedHosts is not null) settings["OAuth:AllowedRedirectHosts"] = allowedHosts;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new OAuthService(db: null!, jwtService: null!, configuration);
    }

    private static bool IsAllowedRedirectUri(OAuthService service, string uri) =>
        (bool)typeof(OAuthService)
            .GetMethod("IsAllowedRedirectUri", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(service, [uri])!;

    private static string Base64Url(byte[] bytes) =>
        (string)typeof(OAuthService)
            .GetMethod("Base64Url", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [bytes])!;

    [Theory]
    [InlineData("https://claude.ai/api/mcp/auth_callback", true)]
    [InlineData("https://claude.com/cb", true)]
    [InlineData("https://chatgpt.com/connector_platform_oauth_redirect", true)]
    [InlineData("https://evil.chatgpt.com/cb", false)]
    [InlineData("https://oauth-redirect.googleusercontent.com/r/user_bound_custom-mcp-1-x", true)]
    [InlineData("https://oauth-redirect-test.googleusercontent.com/a/user_bound_custom-mcp-1-x", true)]
    [InlineData("https://oauth-redirect-sandbox.googleusercontent.com/r/user_bound_custom-mcp-1-x", true)]
    [InlineData("https://googleusercontent.com/cb", false)]
    [InlineData("https://evil.googleusercontent.com/cb", false)]
    [InlineData("https://evil.oauth-redirect.googleusercontent.com/cb", false)]
    [InlineData("https://Claude.AI/cb", true)]
    [InlineData("http://localhost:1234/cb", true)]
    [InlineData("http://127.0.0.1/cb", true)]
    [InlineData("http://[::1]:9/cb", true)]
    [InlineData("https://127.0.0.1/cb", true)]
    [InlineData("http://claude.ai/cb", false)]
    [InlineData("https://sub.claude.ai/cb", false)]
    [InlineData("https://claude.ai.evil.example/cb", false)]
    [InlineData("https://claude.ai/cb#x", false)]
    [InlineData("ws://localhost/cb", false)]
    [InlineData("custom-scheme://cb", false)]
    [InlineData("relative/path", false)]
    public void IsAllowedRedirectUri_DefaultHosts(string uri, bool allowed)
    {
        Assert.Equal(allowed, IsAllowedRedirectUri(CreateService(), uri));
    }

    [Fact]
    public void IsAllowedRedirectUri_ConfiguredHosts_ReplaceTheDefaults()
    {
        var service = CreateService(" example.org , other.test ");

        Assert.True(IsAllowedRedirectUri(service, "https://example.org/cb"));
        Assert.True(IsAllowedRedirectUri(service, "https://other.test/cb"));
        Assert.False(IsAllowedRedirectUri(service, "https://claude.ai/cb"));
        // Loopback stays allowed whatever the configuration.
        Assert.True(IsAllowedRedirectUri(service, "http://localhost:3000/cb"));
    }

    [Fact]
    public void Base64Url_PkceS256OfRfc7636Verifier_MatchesSpecChallenge()
    {
        var hash = SHA256.HashData(Encoding.ASCII.GetBytes("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));
        Assert.Equal("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", Base64Url(hash));
    }

    [Fact]
    public void Base64Url_UsesUrlSafeAlphabetWithoutPadding()
    {
        Assert.Equal("-_8", Base64Url([0xfb, 0xff]));
        Assert.Equal("AA", Base64Url([0x00]));
    }

    [Fact]
    public async Task RegisterClient_NullRedirectUris_Throws()
    {
        var ex = await Assert.ThrowsAsync<OAuthException>(() => CreateService().RegisterClientAsync("x", null, null));
        Assert.Equal("invalid_redirect_uri", ex.Error);
    }

    [Fact]
    public async Task RegisterClient_ElevenRedirectUris_Throws()
    {
        var uris = Enumerable.Range(0, 11).Select(i => $"https://claude.ai/{i}").ToList();
        var ex = await Assert.ThrowsAsync<OAuthException>(() => CreateService().RegisterClientAsync("x", uris, null));
        Assert.Equal("invalid_redirect_uri", ex.Error);
    }

    [Fact]
    public async Task RegisterClient_DisallowedUri_ThrowsNamingItsPositionNotTheUri()
    {
        var ex = await Assert.ThrowsAsync<OAuthException>(() =>
            CreateService().RegisterClientAsync("x", ["https://claude.ai/ok", "https://evil.example/cb"], null));
        Assert.Equal("invalid_redirect_uri", ex.Error);
        Assert.Contains("redirect_uris[1]", ex.Message);
        Assert.DoesNotContain("evil.example", ex.Message);
    }

    [Fact]
    public async Task RegisterClient_UnsupportedAuthMethod_ThrowsInvalidClientMetadata()
    {
        var ex = await Assert.ThrowsAsync<OAuthException>(() =>
            CreateService().RegisterClientAsync("x", ["https://claude.ai/ok"], "private_key_jwt"));
        Assert.Equal("invalid_client_metadata", ex.Error);
    }
}
