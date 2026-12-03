using System.Net;
using api.DTOs;
using api.Tests.Integration.Infrastructure;
using api.Tests.Integration.OAuth;
using Microsoft.EntityFrameworkCore;

namespace api.Tests.Integration.Auth;

// Two requests that use the same refresh token at once (two tabs, a retried request):
// exactly one gets new tokens and the rest are told the token is invalid, never a 500.
[Collection(ApiCollection.Name)]
public class ConcurrentRefreshTests(ApiFactory api)
{
    private const int Rounds = 5;

    [Theory]
    [InlineData(2)]
    [InlineData(8)]
    public async Task Refresh_SameTokenInParallel_OnlyOneSucceeds(int concurrency)
    {
        for (var round = 0; round < Rounds; round++)
        {
            var user = await api.CreateUserAsync();

            var responses = await Task.WhenAll(Enumerable.Range(0, concurrency).Select(_ =>
                api.CreateClient().PostJson("/api/auth/refresh", new { RefreshToken = user.RefreshToken })));

            var ok = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
            Assert.All(responses.Where(r => r != ok), r => Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode));
            var next = await ok.ReadData<AuthResponseDto>();
            await using var db = api.CreateDbContext();
            Assert.Equal([TestHash.Sha256Hex(next.RefreshToken)],
                await db.RefreshToken.Where(r => r.UserId == user.Id).Select(r => r.Token).ToListAsync());
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(8)]
    public async Task OAuthRefresh_SameTokenInParallel_OnlyOneSucceeds(int concurrency)
    {
        for (var round = 0; round < Rounds; round++)
        {
            var user = await api.CreateUserAsync();
            var (client, tokens) = await api.ConnectAsync(user);

            var responses = await Task.WhenAll(Enumerable.Range(0, concurrency).Select(_ =>
                api.RefreshOAuth(client.ClientId, tokens.RefreshToken)));

            var ok = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
            foreach (var rejected in responses.Where(r => r != ok))
            {
                Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
                Assert.Equal("invalid_grant", (await rejected.ReadOAuthError()).Error);
            }
            var next = await ok.ReadTokens();
            await using var db = api.CreateDbContext();
            Assert.Equal([TestHash.Sha256Hex(next.RefreshToken)],
                await db.OAuthRefreshTokens.Where(t => t.UserId == user.Id).Select(t => t.TokenHash).ToListAsync());
        }
    }
}
