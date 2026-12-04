namespace api.Services;
using System.Security.Claims;
using System.IdentityModel.Tokens.Jwt;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using api.DTOs;
using api.Infrastructure;
using System.Security.Cryptography;

public class JwtService : IJwtService
{
    // Claim on access tokens issued to OAuth (MCP) clients.
    public const string ClientIdClaim = "client_id";
    // Web tokens are short-lived: the frontend renews them with the refresh token (kept in an
    // httpOnly cookie) a few minutes before they expire. MCP clients refresh on their own and
    // follow the usual OAuth lifetime.
    public static readonly TimeSpan WebAccessTokenLifetime = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan McpAccessTokenLifetime = TimeSpan.FromHours(1);

    public static TimeSpan AccessTokenLifetime(string? clientId) =>
        clientId is null ? WebAccessTokenLifetime : McpAccessTokenLifetime;

    private readonly IConfiguration _configuration;

    public JwtService(IConfiguration configuration)
    {
        _configuration = configuration;
    }
    public TokensDto GenerateTokens(Guid Id, string Name, string Email, string? clientId = null)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_configuration["Jwt:Key"]!));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var now = DateTime.UtcNow;

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, Id.ToString()),
            new(ClaimTypes.Email, Email),
            new(ClaimTypes.Name, Name),
            // jti lets a single token be revoked (logout); iat lets all MCP tokens
            // issued before a point in time be revoked.
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new(JwtRegisteredClaimNames.Iat, new DateTimeOffset(now).ToUnixTimeSeconds().ToString(), ClaimValueTypes.Integer64)
        };
        if (clientId is not null)
            claims.Add(new Claim(ClientIdClaim, clientId));

        var token = new JwtSecurityToken(
            issuer: _configuration["Jwt:Issuer"],
            // OAuth (MCP) tokens are only valid on /mcp, web tokens only on the REST API.
            audience: clientId is null ? TokenAudiences.Web(_configuration) : TokenAudiences.Mcp(_configuration),
            claims: claims,
            notBefore: now,
            expires: now.Add(AccessTokenLifetime(clientId)),
            signingCredentials: credentials
        );

        var tokenString = new JwtSecurityTokenHandler().WriteToken(token);
        var refreshToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
        return new TokensDto
        {
            AccessToken = tokenString,
            RefreshToken = refreshToken
        };
    }
}
