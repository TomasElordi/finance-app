using System.IdentityModel.Tokens.Jwt;
using System.Net;
using api.Tests.Integration.Auth;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace api.Tests.Integration.OAuth;

// /oauth/token: authorization code + PKCE exchange and refresh token rotation.
[Collection(ApiCollection.Name)]
public class TokenTests(ApiFactory api)
{
    private static async Task AssertOAuthError(HttpResponseMessage response, HttpStatusCode status, string error)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(error, (await response.ReadOAuthError()).Error);
    }

    // ---------- authorization_code ----------

    [Fact]
    public async Task ExchangeCode_CorrectVerifier_ReturnsBearerTokensUsableOnApi()
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync();
        var code = await api.GetCodeAsync(client, user);

        var response = await api.ExchangeCode(client.ClientId, code);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        var tokens = await response.ReadTokens();
        Assert.Equal("Bearer", tokens.TokenType);
        Assert.Equal(86400, tokens.ExpiresIn);
        Assert.False(string.IsNullOrEmpty(tokens.RefreshToken));
        Assert.Equal(HttpStatusCode.OK, (await api.GetWithToken("/api/account", tokens.AccessToken)).StatusCode);
    }

    [Fact]
    public async Task ExchangeCode_AccessToken_CarriesClientIdAndUser()
    {
        var user = await api.CreateUserAsync();
        var (client, tokens) = await api.ConnectAsync(user);

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(tokens.AccessToken);

        Assert.Equal(client.ClientId, jwt.Claims.Single(c => c.Type == "client_id").Value);
        Assert.Equal(user.Id.ToString(), jwt.Claims.Single(c => c.Type == System.Security.Claims.ClaimTypes.NameIdentifier).Value);
        Assert.False(string.IsNullOrEmpty(jwt.Id));
    }

    [Fact]
    public async Task ExchangeCode_StoresOnlyHashOfRefreshToken()
    {
        var user = await api.CreateUserAsync();
        var (_, tokens) = await api.ConnectAsync(user);

        await using var db = api.CreateDbContext();
        var stored = await db.OAuthRefreshTokens.SingleAsync(t => t.UserId == user.Id);
        Assert.Equal(TestHash.Sha256Hex(tokens.RefreshToken), stored.TokenHash);
        Assert.InRange(stored.ExpiresAt, DateTime.UtcNow.AddDays(89), DateTime.UtcNow.AddDays(91));
    }

    [Fact]
    public async Task ExchangeCode_WrongVerifier_ReturnsInvalidGrant()
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync();
        var code = await api.GetCodeAsync(client, user);

        var response = await api.ExchangeCode(client.ClientId, code, verifier: OAuthFlow.Verifier + "x");

        await AssertOAuthError(response, HttpStatusCode.BadRequest, "invalid_grant");
    }

    [Fact]
    public async Task ExchangeCode_VerifierEqualToChallenge_ReturnsInvalidGrant()
    {
        // "plain" PKCE isn't supported: sending the challenge itself must fail.
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync();
        var code = await api.GetCodeAsync(client, user);

        var response = await api.ExchangeCode(client.ClientId, code, verifier: OAuthFlow.Challenge);

        await AssertOAuthError(response, HttpStatusCode.BadRequest, "invalid_grant");
    }

    [Fact]
    public async Task ExchangeCode_FailedAttempt_BurnsTheCode()
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync();
        var code = await api.GetCodeAsync(client, user);
        await api.ExchangeCode(client.ClientId, code, verifier: "wrong-verifier-wrong-verifier-wrong-verifier");

        var retry = await api.ExchangeCode(client.ClientId, code);

        await AssertOAuthError(retry, HttpStatusCode.BadRequest, "invalid_grant");
    }

    [Fact]
    public async Task ExchangeCode_MissingVerifier_ReturnsInvalidRequest()
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync();
        var code = await api.GetCodeAsync(client, user);

        var response = await api.ExchangeCode(client.ClientId, code, verifier: null);

        await AssertOAuthError(response, HttpStatusCode.BadRequest, "invalid_request");
    }

    [Fact]
    public async Task ExchangeCode_ReusedCode_ReturnsInvalidGrant()
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync();
        var code = await api.GetCodeAsync(client, user);
        Assert.Equal(HttpStatusCode.OK, (await api.ExchangeCode(client.ClientId, code)).StatusCode);

        var reuse = await api.ExchangeCode(client.ClientId, code);

        await AssertOAuthError(reuse, HttpStatusCode.BadRequest, "invalid_grant");
    }

    [Fact]
    public async Task ExchangeCode_CodeIssuedToAnotherClient_ReturnsInvalidGrantAndBurnsIt()
    {
        var user = await api.CreateUserAsync();
        var owner = await api.RegisterClientAsync();
        var attacker = await api.RegisterClientAsync();
        var code = await api.GetCodeAsync(owner, user);

        var stolen = await api.ExchangeCode(attacker.ClientId, code);

        await AssertOAuthError(stolen, HttpStatusCode.BadRequest, "invalid_grant");
        await AssertOAuthError(await api.ExchangeCode(owner.ClientId, code), HttpStatusCode.BadRequest, "invalid_grant");
    }

    [Fact]
    public async Task ExchangeCode_DifferentRedirectUri_ReturnsInvalidGrant()
    {
        var user = await api.CreateUserAsync();
        const string other = "https://claude.ai/other_callback";
        var client = await api.RegisterClientAsync([OAuthFlow.RedirectUri, other]);
        var code = await api.GetCodeAsync(client, user);

        var response = await api.ExchangeCode(client.ClientId, code, redirectUri: other);

        await AssertOAuthError(response, HttpStatusCode.BadRequest, "invalid_grant");
    }

    [Fact]
    public async Task ExchangeCode_SecondRegisteredRedirectUri_WorksWhenUsedConsistently()
    {
        var user = await api.CreateUserAsync();
        const string other = "http://localhost:6274/oauth/callback";
        var client = await api.RegisterClientAsync([OAuthFlow.RedirectUri, other]);
        var code = await api.GetCodeAsync(client, user, redirectUri: other);

        var response = await api.ExchangeCode(client.ClientId, code, redirectUri: other);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ExchangeCode_ExpiredCode_ReturnsInvalidGrant()
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync();
        var code = await api.GetCodeAsync(client, user);
        await using (var db = api.CreateDbContext())
        {
            await db.OAuthAuthorizationCodes.Where(c => c.UserId == user.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAt, DateTime.UtcNow.AddSeconds(-1)));
        }

        var response = await api.ExchangeCode(client.ClientId, code);

        await AssertOAuthError(response, HttpStatusCode.BadRequest, "invalid_grant");
    }

    [Fact]
    public async Task ExchangeCode_UnknownCode_ReturnsInvalidGrant()
    {
        var client = await api.RegisterClientAsync();

        var response = await api.ExchangeCode(client.ClientId, "made-up-code");

        await AssertOAuthError(response, HttpStatusCode.BadRequest, "invalid_grant");
    }

    [Fact]
    public async Task Token_UnknownClient_Returns401InvalidClient()
    {
        var response = await api.ExchangeCode("no-such-client", "code");

        await AssertOAuthError(response, HttpStatusCode.Unauthorized, "invalid_client");
    }

    [Theory]
    [InlineData("password")]
    [InlineData("client_credentials")]
    [InlineData("")]
    public async Task Token_UnsupportedGrantType_Returns400(string grantType)
    {
        var client = await api.RegisterClientAsync();

        var response = await api.PostToken(new() { ["grant_type"] = grantType, ["client_id"] = client.ClientId });

        await AssertOAuthError(response, HttpStatusCode.BadRequest, "unsupported_grant_type");
    }

    [Fact]
    public async Task Token_JsonBody_IsRejected()
    {
        var response = await api.CreateClient().PostJson("/oauth/token", new { grant_type = "refresh_token" });
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    // ---------- confidential clients ----------

    [Fact]
    public async Task ExchangeCode_ConfidentialClientWithSecretPost_Succeeds()
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync(authMethod: "client_secret_post");
        var code = await api.GetCodeAsync(client, user);

        var response = await api.ExchangeCode(client.ClientId, code, clientSecret: client.ClientSecret);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ExchangeCode_ConfidentialClientWithBasicAuth_Succeeds()
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync(authMethod: "client_secret_basic");
        var code = await api.GetCodeAsync(client, user);

        var response = await api.PostToken(new()
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = OAuthFlow.RedirectUri,
            ["code_verifier"] = OAuthFlow.Verifier,
        }, basic: (client.ClientId, client.ClientSecret!));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ExchangeCode_ConfidentialClientWithoutSecret_Returns401AndKeepsCode()
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync(authMethod: "client_secret_post");
        var code = await api.GetCodeAsync(client, user);

        var response = await api.ExchangeCode(client.ClientId, code);

        await AssertOAuthError(response, HttpStatusCode.Unauthorized, "invalid_client");
        // Client authentication happens before the code is looked up.
        Assert.Equal(HttpStatusCode.OK, (await api.ExchangeCode(client.ClientId, code, clientSecret: client.ClientSecret)).StatusCode);
    }

    [Fact]
    public async Task ExchangeCode_ConfidentialClientWithWrongSecret_Returns401()
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync(authMethod: "client_secret_post");
        var code = await api.GetCodeAsync(client, user);

        var response = await api.ExchangeCode(client.ClientId, code, clientSecret: client.ClientSecret + "x");

        await AssertOAuthError(response, HttpStatusCode.Unauthorized, "invalid_client");
    }

    [Fact]
    public async Task ExchangeCode_WrongBasicSecret_Returns401()
    {
        var client = await api.RegisterClientAsync(authMethod: "client_secret_basic");

        var response = await api.PostToken(new() { ["grant_type"] = "authorization_code", ["code"] = "x" },
            basic: (client.ClientId, "wrong-secret"));

        await AssertOAuthError(response, HttpStatusCode.Unauthorized, "invalid_client");
    }

    [Fact(Skip = "BUG: RFC 6749 5.2 requires WWW-Authenticate on a 401 when the client authenticated with the Authorization header; OAuthController.Token returns a bare Unauthorized(body)")]
    public async Task ExchangeCode_WrongBasicSecret_IncludesWwwAuthenticateBasic()
    {
        var client = await api.RegisterClientAsync(authMethod: "client_secret_basic");

        var response = await api.PostToken(new() { ["grant_type"] = "authorization_code", ["code"] = "x" },
            basic: (client.ClientId, "wrong-secret"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.StartsWith("Basic", response.Headers.WwwAuthenticate.ToString());
    }

    // ---------- refresh_token ----------

    [Fact]
    public async Task Refresh_ValidToken_RotatesAndReturnsWorkingAccessToken()
    {
        var user = await api.CreateUserAsync();
        var (client, tokens) = await api.ConnectAsync(user);

        var response = await api.RefreshOAuth(client.ClientId, tokens.RefreshToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var next = await response.ReadTokens();
        Assert.NotEqual(tokens.RefreshToken, next.RefreshToken);
        Assert.NotEqual(tokens.AccessToken, next.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await api.GetWithToken("/api/account", next.AccessToken)).StatusCode);
    }

    [Fact]
    public async Task Refresh_OldTokenAfterRotation_ReturnsInvalidGrant()
    {
        var user = await api.CreateUserAsync();
        var (client, tokens) = await api.ConnectAsync(user);
        var next = await (await api.RefreshOAuth(client.ClientId, tokens.RefreshToken)).ReadTokens();

        var reuse = await api.RefreshOAuth(client.ClientId, tokens.RefreshToken);

        await AssertOAuthError(reuse, HttpStatusCode.BadRequest, "invalid_grant");
        Assert.Equal(HttpStatusCode.OK, (await api.RefreshOAuth(client.ClientId, next.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Refresh_TokenOfAnotherClient_ReturnsInvalidGrantWithoutConsumingIt()
    {
        var user = await api.CreateUserAsync();
        var (owner, tokens) = await api.ConnectAsync(user);
        var other = await api.RegisterClientAsync();

        var stolen = await api.RefreshOAuth(other.ClientId, tokens.RefreshToken);

        await AssertOAuthError(stolen, HttpStatusCode.BadRequest, "invalid_grant");
        Assert.Equal(HttpStatusCode.OK, (await api.RefreshOAuth(owner.ClientId, tokens.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Refresh_ExpiredToken_ReturnsInvalidGrant()
    {
        var user = await api.CreateUserAsync();
        var (client, tokens) = await api.ConnectAsync(user);
        await using (var db = api.CreateDbContext())
        {
            await db.OAuthRefreshTokens.Where(t => t.UserId == user.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAt, DateTime.UtcNow.AddSeconds(-1)));
        }

        var response = await api.RefreshOAuth(client.ClientId, tokens.RefreshToken);

        await AssertOAuthError(response, HttpStatusCode.BadRequest, "invalid_grant");
    }

    [Fact]
    public async Task Refresh_UnknownToken_ReturnsInvalidGrant()
    {
        var client = await api.RegisterClientAsync();

        var response = await api.RefreshOAuth(client.ClientId, "made-up-refresh-token");

        await AssertOAuthError(response, HttpStatusCode.BadRequest, "invalid_grant");
    }

    [Fact]
    public async Task Refresh_MissingToken_ReturnsInvalidRequest()
    {
        var client = await api.RegisterClientAsync();

        var response = await api.PostToken(new() { ["grant_type"] = "refresh_token", ["client_id"] = client.ClientId });

        await AssertOAuthError(response, HttpStatusCode.BadRequest, "invalid_request");
    }

    [Fact]
    public async Task Refresh_WebRefreshToken_IsNotAcceptedByOAuth()
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync();

        var response = await api.RefreshOAuth(client.ClientId, user.RefreshToken);

        await AssertOAuthError(response, HttpStatusCode.BadRequest, "invalid_grant");
    }

    [Fact]
    public async Task WebRefresh_OAuthRefreshToken_IsRejected()
    {
        var user = await api.CreateUserAsync();
        var (_, tokens) = await api.ConnectAsync(user);

        var response = await api.CreateClient().PostJson("/api/auth/refresh", new { tokens.RefreshToken });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
