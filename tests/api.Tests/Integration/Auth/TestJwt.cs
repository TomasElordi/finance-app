using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using api.Tests.Integration.Infrastructure;
using Microsoft.IdentityModel.Tokens;

namespace api.Tests.Integration.Auth;

// Hand-built access tokens, to check what the JWT pipeline rejects. Defaults produce a
// token the API accepts; each parameter breaks one thing.
public static class TestJwt
{
    public static string Create(
        Guid? userId,
        string key = ApiFactory.JwtKey,
        string issuer = ApiFactory.Issuer,
        string audience = ApiFactory.Audience,
        DateTime? expires = null,
        bool includeJti = true,
        string? clientId = null,
        DateTime? issuedAt = null)
    {
        var exp = expires ?? DateTime.UtcNow.AddHours(1);
        var iat = issuedAt ?? exp.AddHours(-2);
        var claims = new List<Claim>
        {
            new(ClaimTypes.Email, "someone@test.local"),
            new(ClaimTypes.Name, "Someone"),
            new(JwtRegisteredClaimNames.Iat, new DateTimeOffset(iat).ToUnixTimeSeconds().ToString(), ClaimValueTypes.Integer64),
        };
        if (userId is { } id) claims.Add(new Claim(ClaimTypes.NameIdentifier, id.ToString()));
        if (includeJti) claims.Add(new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")));
        if (clientId is not null) claims.Add(new Claim("client_id", clientId));

        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(issuer, audience, claims, notBefore: iat, expires: exp, signingCredentials: credentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    // Unsigned token ("alg": "none") with otherwise valid claims.
    public static string CreateUnsigned(Guid userId)
    {
        var token = new JwtSecurityToken(ApiFactory.Issuer, ApiFactory.Audience,
            [
                new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            ],
            notBefore: DateTime.UtcNow.AddMinutes(-1), expires: DateTime.UtcNow.AddHours(1));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public static async Task<HttpResponseMessage> GetWithToken(this ApiFactory api, string url, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await api.CreateClient().SendAsync(request);
    }

    public static async Task<HttpResponseMessage> PostWithToken(this ApiFactory api, string url, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await api.CreateClient().SendAsync(request);
    }
}
