using System.Net;
using api.DTOs;
using api.Mcp;
using api.Services;
using api.Tests.Integration.Infrastructure;
using Microsoft.AspNetCore.Http;
using System.Security.Claims;
using static api.Tests.Integration.Investments.InvestmentApi;

namespace api.Tests.Integration.Investments;

// A holding can be archived only with quantity 0. Archived, it keeps its history and
// totals but leaves the targets, the contribution plan and quote fetching, and takes no
// trades until it's unarchived.
[Collection(ApiCollection.Name)]
public class ArchiveTests(ApiFactory api)
{
    private static Task<HttpResponseMessage> ArchiveAsync(TestUser user, Guid id) =>
        user.Client.PostAsync($"{Base}/holdings/{id}/archive", null);

    private static Task<HttpResponseMessage> UnarchiveAsync(TestUser user, Guid id) =>
        user.Client.PostAsync($"{Base}/holdings/{id}/unarchive", null);

    // A holding that was bought and fully sold: quantity 0 and a realized gain of 10 USD.
    private static async Task<InvestmentHoldingDto> SoldOutAsync(TestUser user, Guid groupId, string ticker = "SOLD")
    {
        var holding = await user.CreateHoldingAsync(groupId, ticker: ticker, targetPercent: 40);
        await user.TradeAsync(holding.Id, "Buy", 10, 1000);
        return await user.TradeAsync(holding.Id, "Sell", 10, 2000);
    }

    [Fact]
    public async Task Archive_QuantityZero_ArchivesAndKeepsHistory()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000, targetAmountUsd: 1000);
        var group = await user.CreateGroupAsync();
        var sold = await SoldOutAsync(user, group.Id);
        await user.PostIncomeAsync(sold.Id, 5);
        var active = await user.CreateHoldingAsync(group.Id, ticker: "KEEP", targetPercent: 60);

        var response = await ArchiveAsync(user, sold.Id);

        var archived = await response.ReadData<InvestmentHoldingDto>();
        Assert.True(archived.Archived);
        Assert.NotNull(archived.ArchivedAt);
        Assert.Equal(0m, archived.TargetAmountUsd);
        Assert.Equal(40m, archived.TargetPercent); // kept, to come back on unarchive
        var portfolio = await user.GetPortfolioAsync();
        Assert.Equal(60m, portfolio.TargetPercent);
        Assert.Equal(60m, portfolio.Groups.Single().TargetPercent);
        Assert.Equal(10m, portfolio.RealizedGainUsd);
        Assert.Equal(5m, portfolio.IncomeUsd);
        Assert.Equal(2, portfolio.Groups.Single().Holdings.Count);
        Assert.Single((await user.GetActivityAsync(sold.Id)).Trades.Where(t => t.Type == global::api.Models.Enums.InvestmentTradeType.Sell));
        await using var db = api.CreateDbContext();
        Assert.NotNull((await db.InvestmentHoldings.FindAsync(sold.Id))!.ArchivedAt);
        Assert.Null((await db.InvestmentHoldings.FindAsync(active.Id))!.ArchivedAt);
    }

    [Fact]
    public async Task Archive_NeverBought_IsAllowed()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var response = await ArchiveAsync(user, holding.Id);

        Assert.True((await response.ReadData<InvestmentHoldingDto>()).Archived);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0.01)]
    public async Task Archive_WithUnits_Returns400AndStaysActive(decimal units)
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();
        await user.TradeAsync(holding.Id, "Buy", units, 1000);

        var response = await ArchiveAsync(user, holding.Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.Null((await db.InvestmentHoldings.FindAsync(holding.Id))!.ArchivedAt);
    }

    [Fact]
    public async Task Archive_Twice_KeepsTheFirstDate()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();
        var first = await (await ArchiveAsync(user, holding.Id)).ReadData<InvestmentHoldingDto>();

        var second = await (await ArchiveAsync(user, holding.Id)).ReadData<InvestmentHoldingDto>();

        Assert.Equal(first.ArchivedAt, second.ArchivedAt);
    }

    [Fact]
    public async Task Unarchive_RestoresTargetAndAcceptsTradesAgain()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000, targetAmountUsd: 1000);
        var group = await user.CreateGroupAsync();
        var sold = await SoldOutAsync(user, group.Id);
        await ArchiveAsync(user, sold.Id);

        var response = await UnarchiveAsync(user, sold.Id);

        var holding = await response.ReadData<InvestmentHoldingDto>();
        Assert.False(holding.Archived);
        Assert.Null(holding.ArchivedAt);
        Assert.Equal(400m, holding.TargetAmountUsd);
        Assert.Equal(40m, (await user.GetPortfolioAsync()).TargetPercent);
        Assert.Equal(HttpStatusCode.OK, (await user.PostTradeAsync(sold.Id, "Buy", 1, 1000)).StatusCode);
    }

    [Fact]
    public async Task Unarchive_ActiveHolding_IsANoOp()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var response = await UnarchiveAsync(user, holding.Id);

        Assert.False((await response.ReadData<InvestmentHoldingDto>()).Archived);
    }

    [Fact]
    public async Task AddTrade_OnArchivedHolding_Returns400()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();
        await ArchiveAsync(user, holding.Id);

        var response = await user.PostTradeAsync(holding.Id, "Buy", 1, 1000);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty((await user.GetActivityAsync(holding.Id)).Trades);
    }

    [Fact]
    public async Task DeleteTrade_OnArchivedHolding_Returns400AndKeepsQuantityZero()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();
        var sold = await SoldOutAsync(user, group.Id);
        await ArchiveAsync(user, sold.Id);
        var sell = (await user.GetActivityAsync(sold.Id)).Trades
            .Single(t => t.Type == global::api.Models.Enums.InvestmentTradeType.Sell);

        // Deleting the sell would bring the units back into an archived holding.
        var response = await user.Client.DeleteAsync($"{Base}/trades/{sell.Id}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(2, (await user.GetActivityAsync(sold.Id)).Trades.Count);
        Assert.Equal(0m, (await user.GetPortfolioAsync()).Groups.Single().Holdings.Single().Quantity);
    }

    [Fact]
    public async Task Simulate_LeavesArchivedHoldingsOut()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();
        var sold = await SoldOutAsync(user, group.Id);
        await ArchiveAsync(user, sold.Id);
        await user.CreateHoldingAsync(group.Id, ticker: "KEEP", targetPercent: 60);

        var plan = await (await user.Client.PostJson($"{Base}/simulate", new { amount = 10, currency = "USD" }))
            .ReadData<ContributionPlanDto>();

        Assert.Equal("KEEP", Assert.Single(plan.Lines).Ticker);
    }

    [Fact]
    public async Task Archive_UnknownId_Returns404()
    {
        var user = await api.CreateUserAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await ArchiveAsync(user, Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await UnarchiveAsync(user, Guid.NewGuid())).StatusCode);
    }

    [Fact]
    public async Task ArchiveAndUnarchive_OtherUsersHolding_Return404AndChangeNothing()
    {
        var owner = await api.CreateUserAsync();
        var (_, holding) = await owner.CreateGroupAndHoldingAsync();
        var intruder = await api.CreateUserAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await ArchiveAsync(intruder, holding.Id)).StatusCode);
        await ArchiveAsync(owner, holding.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await UnarchiveAsync(intruder, holding.Id)).StatusCode);

        await using var db = api.CreateDbContext();
        Assert.NotNull((await db.InvestmentHoldings.FindAsync(holding.Id))!.ArchivedAt);
    }

    [Fact]
    public async Task Archive_WithoutToken_Returns401()
    {
        var client = api.CreateClient();

        var response = await client.PostAsync($"{Base}/holdings/{Guid.NewGuid()}/archive", null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ---- MCP: same rules through archive_investment ----

    private sealed class FixedUser(Guid userId) : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString())], "test")),
        };
    }

    [Fact]
    public async Task McpArchive_QuantityZero_ArchivesAndUnarchives()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();
        await SoldOutAsync(user, group.Id, "SOLD");
        await using var db = api.CreateDbContext();
        var tools = new InvestmentTools(new InvestmentService(db, TimeProvider.System), new FixedUser(user.Id), TimeProvider.System);

        Assert.True(Assert.IsType<InvestmentHoldingDto>(await tools.ArchiveInvestment("sold")).Archived);
        Assert.False(Assert.IsType<InvestmentHoldingDto>(await tools.ArchiveInvestment("SOLD", archived: false)).Archived);
    }

    [Fact]
    public async Task McpArchive_WithUnits_IsRejectedLikeRest()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();
        await user.TradeAsync(holding.Id, "Buy", 1, 1000);
        await using var db = api.CreateDbContext();
        var tools = new InvestmentTools(new InvestmentService(db, TimeProvider.System), new FixedUser(user.Id), TimeProvider.System);

        var result = await tools.ArchiveInvestment(holding.Ticker);

        Assert.StartsWith("Validation error", Assert.IsType<string>(result));
        Assert.Equal(HttpStatusCode.BadRequest, (await ArchiveAsync(user, holding.Id)).StatusCode);
    }

    [Fact]
    public async Task McpArchive_OtherUsersTicker_ReturnsNotFound()
    {
        var owner = await api.CreateUserAsync();
        var group = await owner.CreateGroupAsync();
        var holding = await owner.CreateHoldingAsync(group.Id, ticker: "OWNED");
        var intruder = await api.CreateUserAsync();
        await using var db = api.CreateDbContext();
        var tools = new InvestmentTools(new InvestmentService(db, TimeProvider.System), new FixedUser(intruder.Id), TimeProvider.System);

        var result = await tools.ArchiveInvestment("OWNED");

        Assert.StartsWith("Not found", Assert.IsType<string>(result));
        await using var check = api.CreateDbContext();
        Assert.Null((await check.InvestmentHoldings.FindAsync(holding.Id))!.ArchivedAt);
    }
}
