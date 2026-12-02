using System.Net;
using System.Net.Http.Json;
using api.Tests.Integration.Infrastructure;
using Microsoft.AspNetCore.Hosting;

namespace api.Tests.Integration.Security;

// Checks for the hardening done after the 2026-11 review: errors handled in one place,
// validation in services (same rules for REST and MCP), amount caps and rate limits.
[Collection(ApiCollection.Name)]
public class HardeningTests(ApiFactory api)
{
    [Theory]
    [InlineData("/api/report/income-statement?year=2026&month=13")]
    [InlineData("/api/report/income-statement?year=0&month=0")]
    [InlineData("/api/report/balance-sheet?year=99999")]
    [InlineData("/api/report/expense-trend?year=2026&month=1&months=0")]
    [InlineData("/api/report/expense-trend?year=2026&month=1&months=999")]
    [InlineData("/api/budget?year=2026&month=0")]
    [InlineData("/api/budget/summary?year=1&month=1")]
    [InlineData("/api/budget/overview?year=2026&month=99")]
    [InlineData("/api/card/statement?year=2026&month=0")]
    public async Task InvalidPeriod_Returns400NotServerError(string url)
    {
        var user = await api.CreateUserAsync();
        var response = await user.Client.GetAsync(url);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False((await response.ReadApi<object>()).Success);
    }

    [Fact]
    public async Task CreateAccount_DuplicateNameIgnoringCase_Returns409()
    {
        var user = await api.CreateUserAsync();
        (await user.Client.PostJson("/api/account", new { Name = "Banco", Nature = "Asset" })).EnsureSuccessStatusCode();

        var response = await user.Client.PostJson("/api/account", new { Name = "  banco ", Nature = "Asset" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task CreateAccount_SameNameDifferentNature_IsAllowed()
    {
        var user = await api.CreateUserAsync();
        (await user.Client.PostJson("/api/account", new { Name = "Tarjeta", Nature = "Liability" })).EnsureSuccessStatusCode();
        var response = await user.Client.PostJson("/api/account", new { Name = "Tarjeta", Nature = "Expense" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task CreateAccount_NameIsTrimmed()
    {
        var user = await api.CreateUserAsync();
        var account = await (await user.Client.PostJson("/api/account", new { Name = "  Caja  ", Nature = "Asset" }))
            .ReadData<api.DTOs.AccountResponseDto>();
        Assert.Equal("Caja", account.Name);
    }

    [Fact]
    public async Task DeleteAccount_OfAnotherUser_Returns404AndKeepsIt()
    {
        var owner = await api.CreateUserAsync();
        var other = await api.CreateUserAsync();
        var account = await (await owner.Client.PostJson("/api/account", new { Name = "Ahorros", Nature = "Asset" }))
            .ReadData<api.DTOs.AccountResponseDto>();

        var response = await other.Client.DeleteAsync($"/api/account/{account.Id}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.NotNull(await db.Accounts.FindAsync(account.Id));
    }

    [Fact]
    public async Task CardItem_AmountOverLimit_Returns400()
    {
        var user = await api.CreateUserAsync();
        object Item(decimal amount) => new
        {
            Name = "Tele", Amount = amount, Type = "Expense", Installments = 1, CurrentInstallment = 1,
            Year = 2026, Month = 1,
        };

        var tooBig = await user.Client.PostJson("/api/card/items", Item(1_000_000_000_000_000m));
        var atLimit = await user.Client.PostJson("/api/card/items", Item(1_000_000_000_000m));

        Assert.Equal(HttpStatusCode.BadRequest, tooBig.StatusCode);
        Assert.Contains("no puede superar", (await tooBig.ReadApi<object>()).Message);
        Assert.Equal(HttpStatusCode.OK, atLimit.StatusCode);
    }

    [Fact]
    public async Task OAuthRegister_RedirectUriTooLong_IsRejected()
    {
        var client = api.CreateClient();
        var response = await client.PostAsJsonAsync("/oauth/register", new
        {
            client_name = "x",
            redirect_uris = new[] { "https://claude.ai/api/mcp/auth_callback?" + new string('a', 5000) },
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(text.Length < 1000, "The error must not echo the whole URI.");
    }

    [Fact]
    public async Task Registration_IsRateLimitedPerAddress()
    {
        using var limited = api.WithWebHostBuilder(b => b.UseSetting("RateLimiting:Enabled", "true"));
        var client = limited.CreateClient();

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 12; i++)
        {
            var response = await client.PostAsJsonAsync("/oauth/register", new { client_name = "x", redirect_uris = Array.Empty<string>() });
            statuses.Add(response.StatusCode);
        }

        Assert.All(statuses.Take(10), s => Assert.NotEqual(HttpStatusCode.TooManyRequests, s));
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[^1]);
    }
}
