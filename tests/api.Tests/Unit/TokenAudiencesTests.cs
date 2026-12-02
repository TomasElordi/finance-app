using System.IdentityModel.Tokens.Jwt;
using api.Infrastructure;
using api.Services;
using Microsoft.Extensions.Configuration;

namespace api.Tests.Unit;

public class TokenAudiencesTests
{
    private static IConfiguration Config(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(
                values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            {
                ["Jwt:Key"] = "unit-tests-signing-key-0123456789abcdef0123",
                ["Jwt:Issuer"] = "finance-api",
                ["Jwt:Audience"] = "finance-app",
            })
            .Build();

    [Theory]
    [InlineData("https://api.example.test", "https://api.example.test/mcp")]
    [InlineData("https://api.example.test/", "https://api.example.test/mcp")]
    public void Mcp_WithOAuthIssuer_IsTheMcpResourceUri(string issuer, string expected) =>
        Assert.Equal(expected, TokenAudiences.Mcp(Config(("OAuth:Issuer", issuer))));

    [Fact]
    public void Mcp_WithoutOAuthIssuer_IsFixedAndDifferentFromWeb()
    {
        var config = Config();

        Assert.Equal("finance-app-mcp", TokenAudiences.Mcp(config));
        Assert.NotEqual(TokenAudiences.Web(config), TokenAudiences.Mcp(config));
    }

    [Fact]
    public void Mcp_ExplicitSetting_Wins() =>
        Assert.Equal("custom", TokenAudiences.Mcp(Config(("OAuth:Issuer", "https://x.test"), ("Jwt:McpAudience", "custom"))));

    [Fact]
    public void ValidMcpAudiences_AcceptsLegacyByDefault_AndNotOnceDisabled()
    {
        var issuer = ("OAuth:Issuer", (string?)"https://x.test");

        Assert.Equal(["https://x.test/mcp", "finance-app"], TokenAudiences.ValidMcpAudiences(Config(issuer)));
        Assert.Equal(["https://x.test/mcp"],
            TokenAudiences.ValidMcpAudiences(Config(issuer, ("Jwt:AcceptLegacyMcpAudience", "false"))));
    }

    [Fact]
    public void JwtService_PicksAudienceByClientId()
    {
        var service = new JwtService(Config(("OAuth:Issuer", "https://x.test")));
        var handler = new JwtSecurityTokenHandler();
        var userId = Guid.NewGuid();

        var web = handler.ReadJwtToken(service.GenerateTokens(userId, "Ana", "a@t.io").AccessToken);
        var mcp = handler.ReadJwtToken(service.GenerateTokens(userId, "Ana", "a@t.io", clientId: "c").AccessToken);

        Assert.Equal(["finance-app"], web.Audiences);
        Assert.Equal(["https://x.test/mcp"], mcp.Audiences);
    }
}
