using System.Net;
using api.Models;
using api.Tests.Integration.Auth;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace api.Tests.Integration.OAuth;

// OAuthClient.LastUsedAt and the deletion of clients that are never used or stop being used.
[Collection(ApiCollection.Name)]
public class ClientHousekeepingTests(ApiFactory api)
{
    private async Task<DateTime?> LastUsedAt(string clientId)
    {
        await using var db = api.CreateDbContext();
        return (await db.OAuthClients.SingleAsync(c => c.ClientId == clientId)).LastUsedAt;
    }

    private async Task<string> InsertClientAsync(DateTime createdAt, DateTime? lastUsedAt)
    {
        var clientId = $"stale-{Guid.NewGuid():N}";
        await using var db = api.CreateDbContext();
        db.OAuthClients.Add(new OAuthClient
        {
            Id = Guid.NewGuid(),
            ClientId = clientId,
            Name = "test",
            RedirectUris = [OAuthFlow.RedirectUri],
            CreatedAt = createdAt,
            LastUsedAt = lastUsedAt,
        });
        await db.SaveChangesAsync();
        return clientId;
    }

    private async Task<bool> Exists(string clientId)
    {
        await using var db = api.CreateDbContext();
        return await db.OAuthClients.AnyAsync(c => c.ClientId == clientId);
    }

    [Fact]
    public async Task NewClient_HasNoLastUsedAt()
    {
        var client = await api.RegisterClientAsync();
        Assert.Null(await LastUsedAt(client.ClientId));
    }

    [Fact]
    public async Task IssuingACode_SetsLastUsedAt()
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync();
        var before = DateTime.UtcNow.AddSeconds(-5);

        await api.GetCodeAsync(client, user);

        Assert.True(await LastUsedAt(client.ClientId) >= before);
    }

    [Fact]
    public async Task ExchangeAndRefresh_UpdateLastUsedAt()
    {
        var user = await api.CreateUserAsync();
        var (client, tokens) = await api.ConnectAsync(user);
        await using (var db = api.CreateDbContext())
            await db.OAuthClients.Where(c => c.ClientId == client.ClientId)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.LastUsedAt, DateTime.UtcNow.AddDays(-30)));
        var before = DateTime.UtcNow.AddSeconds(-5);

        var response = await api.RefreshOAuth(client.ClientId, tokens.RefreshToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(await LastUsedAt(client.ClientId) >= before);
    }

    [Fact]
    public async Task FailedLogin_DoesNotSetLastUsedAt()
    {
        var user = await api.CreateUserAsync();
        var client = await api.RegisterClientAsync();

        await api.PostAuthorize(OAuthFlow.AuthorizeParams(client), user.Email, "wrong-password");

        Assert.Null(await LastUsedAt(client.ClientId));
    }

    [Fact]
    public async Task Registering_DeletesNeverUsedClientsOlderThanADay()
    {
        var stale = await InsertClientAsync(DateTime.UtcNow.AddDays(-1).AddMinutes(-5), lastUsedAt: null);
        var recent = await InsertClientAsync(DateTime.UtcNow.AddHours(-23), lastUsedAt: null);

        await api.RegisterClientAsync();

        Assert.False(await Exists(stale));
        Assert.True(await Exists(recent));
    }

    [Fact]
    public async Task Registering_DeletesClientsUnusedFor90Days_WithTheirTokens()
    {
        var user = await api.CreateUserAsync();
        var (idle, _) = await api.ConnectAsync(user);
        var (active, activeTokens) = await api.ConnectAsync(user);
        await using (var db = api.CreateDbContext())
        {
            await db.OAuthClients.Where(c => c.ClientId == idle.ClientId).ExecuteUpdateAsync(s => s
                .SetProperty(c => c.CreatedAt, DateTime.UtcNow.AddDays(-200))
                .SetProperty(c => c.LastUsedAt, DateTime.UtcNow.AddDays(-91)));
            await db.OAuthClients.Where(c => c.ClientId == active.ClientId).ExecuteUpdateAsync(s => s
                .SetProperty(c => c.CreatedAt, DateTime.UtcNow.AddDays(-200))
                .SetProperty(c => c.LastUsedAt, DateTime.UtcNow.AddDays(-89)));
        }

        await api.RegisterClientAsync();

        Assert.False(await Exists(idle.ClientId));
        Assert.True(await Exists(active.ClientId));
        await using (var db = api.CreateDbContext())
            Assert.False(await db.OAuthRefreshTokens.AnyAsync(t => t.Client.ClientId == idle.ClientId));
        Assert.Equal(HttpStatusCode.OK, (await api.RefreshOAuth(active.ClientId, activeTokens.RefreshToken)).StatusCode);
    }
}
