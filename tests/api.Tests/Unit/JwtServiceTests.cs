using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using api.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace api.Tests.Unit;

public class JwtServiceTests
{
    private const string Key = "unit-tests-signing-key-0123456789abcdef0123";
    private const string Issuer = "https://issuer.test";
    private const string Audience = "audience-test";

    private static JwtService CreateService() => new(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:Key"] = Key, ["Jwt:Issuer"] = Issuer, ["Jwt:Audience"] = Audience,
        })
        .Build());

    private static readonly Guid UserId = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private static ClaimsPrincipal Validate(string token) =>
        new JwtSecurityTokenHandler().ValidateToken(token, new TokenValidationParameters
        {
            ValidIssuer = Issuer,
            ValidAudience = Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Key)),
        }, out _);

    [Fact]
    public void GenerateTokens_AccessToken_IsSignedForConfiguredIssuerAndAudience()
    {
        var tokens = CreateService().GenerateTokens(UserId, "Ana", "ana@test.local");

        var principal = Validate(tokens.AccessToken);

        Assert.Equal(UserId.ToString(), principal.FindFirst(ClaimTypes.NameIdentifier)?.Value);
        Assert.Equal("ana@test.local", principal.FindFirst(ClaimTypes.Email)?.Value);
        Assert.Equal("Ana", principal.FindFirst(ClaimTypes.Name)?.Value);
    }

    [Fact]
    public void GenerateTokens_WebAccessToken_HasJtiIatAnd15MinuteLifetime()
    {
        var before = DateTime.UtcNow.AddSeconds(-1);
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(CreateService().GenerateTokens(UserId, "Ana", "a@t.io").AccessToken);

        Assert.False(string.IsNullOrEmpty(jwt.Id));
        Assert.InRange(jwt.IssuedAt, before, DateTime.UtcNow.AddSeconds(1));
        Assert.Equal(TimeSpan.FromMinutes(15), JwtService.WebAccessTokenLifetime);
        Assert.Equal(JwtService.WebAccessTokenLifetime.TotalSeconds, (jwt.ValidTo - jwt.ValidFrom).TotalSeconds, 1.0);
        Assert.Equal(SecurityAlgorithms.HmacSha256, jwt.Header.Alg);
    }

    [Fact]
    public void GenerateTokens_McpAccessToken_HasOneHourLifetime()
    {
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(
            CreateService().GenerateTokens(UserId, "Ana", "a@t.io", clientId: "client-1").AccessToken);

        Assert.Equal(TimeSpan.FromHours(1), JwtService.McpAccessTokenLifetime);
        Assert.Equal(JwtService.McpAccessTokenLifetime.TotalSeconds, (jwt.ValidTo - jwt.ValidFrom).TotalSeconds, 1.0);
    }

    [Fact]
    public void GenerateTokens_TwoCalls_ProduceDifferentJtiAndRefreshTokens()
    {
        var service = CreateService();
        var a = service.GenerateTokens(UserId, "Ana", "a@t.io");
        var b = service.GenerateTokens(UserId, "Ana", "a@t.io");
        var handler = new JwtSecurityTokenHandler();

        Assert.NotEqual(handler.ReadJwtToken(a.AccessToken).Id, handler.ReadJwtToken(b.AccessToken).Id);
        Assert.NotEqual(a.RefreshToken, b.RefreshToken);
    }

    [Fact]
    public void GenerateTokens_RefreshToken_Is64RandomBytesInBase64()
    {
        var refresh = CreateService().GenerateTokens(UserId, "Ana", "a@t.io").RefreshToken;
        Assert.Equal(64, Convert.FromBase64String(refresh).Length);
    }

    [Fact]
    public void GenerateTokens_WithoutClientId_HasNoClientIdClaim()
    {
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(CreateService().GenerateTokens(UserId, "Ana", "a@t.io").AccessToken);
        Assert.DoesNotContain(jwt.Claims, c => c.Type == JwtService.ClientIdClaim);
    }

    [Fact]
    public void GenerateTokens_WithClientId_AddsClientIdClaim()
    {
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(
            CreateService().GenerateTokens(UserId, "Ana", "a@t.io", clientId: "client-abc").AccessToken);
        Assert.Equal("client-abc", jwt.Claims.Single(c => c.Type == JwtService.ClientIdClaim).Value);
    }

    // ---------- AccessTokenInfo.From ----------

    [Fact]
    public void AccessTokenInfo_FromJsonWebToken_ReadsJtiDatesAndClientId()
    {
        var raw = CreateService().GenerateTokens(UserId, "Ana", "a@t.io", clientId: "client-abc").AccessToken;
        var token = new JsonWebToken(raw);

        var info = AccessTokenInfo.From(token);

        Assert.NotNull(info);
        Assert.Equal(token.Id, info.Jti);
        Assert.Equal(token.IssuedAt, info.IssuedAt);
        Assert.Equal(token.ValidTo, info.ExpiresAt);
        Assert.Equal("client-abc", info.ClientId);
    }

    [Fact]
    public void AccessTokenInfo_FromJsonWebTokenWithoutClientId_HasNullClientId()
    {
        var raw = CreateService().GenerateTokens(UserId, "Ana", "a@t.io").AccessToken;
        Assert.Null(AccessTokenInfo.From(new JsonWebToken(raw))!.ClientId);
    }

    [Fact]
    public void AccessTokenInfo_FromJwtSecurityToken_ReadsJtiAndClientId()
    {
        var raw = CreateService().GenerateTokens(UserId, "Ana", "a@t.io", clientId: "client-abc").AccessToken;
        var token = new JwtSecurityTokenHandler().ReadJwtToken(raw);

        var info = AccessTokenInfo.From(token);

        Assert.NotNull(info);
        Assert.Equal(token.Id, info.Jti);
        Assert.Equal("client-abc", info.ClientId);
    }

    [Fact]
    public void AccessTokenInfo_TokenWithoutJti_ReturnsNull()
    {
        var raw = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(Issuer, Audience,
            [new Claim(ClaimTypes.NameIdentifier, UserId.ToString())], expires: DateTime.UtcNow.AddHours(1)));

        Assert.Null(AccessTokenInfo.From(new JsonWebToken(raw)));
        Assert.Null(AccessTokenInfo.From(new JwtSecurityTokenHandler().ReadJwtToken(raw)));
    }

    [Fact]
    public void AccessTokenInfo_OtherTokenType_ReturnsNull()
    {
        Assert.Null(AccessTokenInfo.From(new OtherToken()));
    }

    // A SecurityToken that is neither a JsonWebToken nor a JwtSecurityToken.
    private sealed class OtherToken : SecurityToken
    {
        public override string Id => "some-id";
        public override string Issuer => "";
        public override SecurityKey SecurityKey => null!;
        public override SecurityKey SigningKey { get; set; } = null!;
        public override DateTime ValidFrom => DateTime.UtcNow;
        public override DateTime ValidTo => DateTime.UtcNow.AddHours(1);
    }
}
