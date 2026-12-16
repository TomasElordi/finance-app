using System.Net;
using System.Security.Claims;
using api.DTOs;
using api.Mcp;
using api.Models.Enums;
using api.Services;
using api.Tests.Integration.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using static api.Tests.Integration.Investments.InvestmentApi;

namespace api.Tests.Integration.Investments;

// "Ajustar PPC al broker": PUT /api/investments/broker-ppc and the set_broker_ppc tool rescale
// a holding's buys so its PPC matches the broker's, keeping the trades.
[Collection(ApiCollection.Name)]
public class BrokerPpcTests(ApiFactory api)
{
    private static readonly DateOnly D1 = new(2026, 3, 2);
    private static readonly DateOnly D2 = new(2026, 3, 10);
    private static readonly DateOnly D3 = new(2026, 4, 6);

    // Buys 10 at US$ 1 and 10 at US$ 1.5, sells 5 at US$ 2 (dollar 1000): 15 units, PPC 1.25,
    // realized gain 3.75.
    private async Task<(TestUser User, InvestmentHoldingDto Holding)> ArrangeAsync(string? marketSymbol = null)
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();
        var holding = await user.CreateHoldingAsync(group.Id, priceArs: 2000, marketSymbol: marketSymbol);
        await user.TradeAsync(holding.Id, "Buy", 10, 1000, date: D1);
        await user.TradeAsync(holding.Id, "Buy", 10, 1500, date: D2);
        holding = await user.TradeAsync(holding.Id, "Sell", 5, 2000, date: D3);
        Assert.Equal(1.25m, holding.AverageCostUsd);
        return (user, holding);
    }

    private static Task<HttpResponseMessage> PutAsync(TestUser user, params object[] items) =>
        user.Client.PutJson($"{Base}/broker-ppc", new { items });

    private static async Task<InvestmentHoldingDto> HoldingAsync(TestUser user) =>
        (await user.GetPortfolioAsync()).Groups.SelectMany(g => g.Holdings).Single();

    private async Task AssertUnchangedAsync(TestUser user)
    {
        var holding = await HoldingAsync(user);
        Assert.Equal(1.25m, holding.AverageCostUsd);
        Assert.Equal(3.75m, holding.RealizedGainUsd);
        await using var db = api.CreateDbContext();
        Assert.All(await db.InvestmentTrades.Where(t => t.HoldingId == holding.Id).ToListAsync(),
            t => Assert.Equal(1000m, t.UsdRate));
    }

    [Fact]
    public async Task SetBrokerPpc_RescalesTheBuysAndKeepsTheSells()
    {
        var (user, holding) = await ArrangeAsync();

        var response = await PutAsync(user, new { holdingId = holding.Id, averageCostUsd = 1.5m, quantity = 15m });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = (await response.ReadData<InvestmentPortfolioDto>()).Groups.Single().Holdings.Single();
        Assert.Equal(15m, updated.Quantity);
        Assert.Equal(1.5m, updated.AverageCostUsd);
        // The sell's proceeds (10) against the new cost of 5 units (7.5).
        Assert.Equal(2.5m, updated.RealizedGainUsd);

        await using var db = api.CreateDbContext();
        var trades = await db.InvestmentTrades.Where(t => t.HoldingId == holding.Id).ToListAsync();
        var first = trades.Single(t => t.Date == D1);
        Assert.Equal(1.2m, first.PriceUsd);
        Assert.Equal(1000m, first.PriceArs);
        Assert.Equal(1000m / 1.2m, first.UsdRate);
        Assert.Equal(1.8m, trades.Single(t => t.Date == D2).PriceUsd);
        var sell = trades.Single(t => t.Type == InvestmentTradeType.Sell);
        Assert.Equal(2m, sell.PriceUsd);
        Assert.Equal(1000m, sell.UsdRate);
        var stored = await db.InvestmentHoldings.SingleAsync(h => h.Id == holding.Id);
        Assert.Equal(30m, stored.InvestedUsd);
        // Today's snapshot follows.
        var snapshot = await db.InvestmentSnapshots.SingleAsync(s => s.UserId == user.Id && s.Date == TodayAr);
        Assert.Equal(22.5m, snapshot.CostUsd);
    }

    [Fact]
    public async Task SetBrokerPpc_WithFees_KeepsThem()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync(usdRate: 1000);
        await user.TradeAsync(holding.Id, "Buy", 10, 1000, feeArs: 1000, date: D1); // PPC 1, fees 1

        var response = await PutAsync(user, new { holdingId = holding.Id, averageCostUsd = 1.1m });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await HoldingAsync(user);
        Assert.Equal(1.1m, updated.AverageCostUsd);
        Assert.Equal(1m, updated.FeesUsd);
        Assert.Equal(12m, updated.InvestedUsd); // 11 + the fee
        await using var db = api.CreateDbContext();
        var trade = await db.InvestmentTrades.SingleAsync(t => t.HoldingId == holding.Id);
        Assert.Equal(1m, trade.FeeUsd);
        Assert.Equal(1000m, trade.FeeArs);
    }

    [Fact]
    public async Task SetBrokerPpc_WithoutQuantity_SkipsTheQuantityCheck()
    {
        var (user, holding) = await ArrangeAsync();

        var response = await PutAsync(user, new { holdingId = holding.Id, averageCostUsd = 1m });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1m, (await HoldingAsync(user)).AverageCostUsd);
    }

    // ---- Validations: 400, nothing saved ----

    [Theory]
    [InlineData(1.5, 14)]    // a trade is missing
    [InlineData(3, 15)]      // more than twice: likely in pesos
    [InlineData(0.6, 15)]    // less than half
    [InlineData(0, 15)]
    [InlineData(-1, 15)]
    [InlineData(1.5, 0)]
    [InlineData(1.5, -15)]
    public async Task SetBrokerPpc_Invalid_Returns400AndChangesNothing(decimal ppc, decimal quantity)
    {
        var (user, holding) = await ArrangeAsync();

        var response = await PutAsync(user, new { holdingId = holding.Id, averageCostUsd = ppc, quantity });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertUnchangedAsync(user);
    }

    [Fact]
    public async Task SetBrokerPpc_QuantityMismatch_SaysBothQuantities()
    {
        var (user, holding) = await ArrangeAsync();

        var response = await PutAsync(user, new { holdingId = holding.Id, averageCostUsd = 1.5m, quantity = 14m });

        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("15", body);
        Assert.Contains("14", body);
    }

    [Fact]
    public async Task SetBrokerPpc_OverMoneyMax_Returns400()
    {
        var (user, holding) = await ArrangeAsync();

        var response = await PutAsync(user, new { holdingId = holding.Id, averageCostUsd = Money.Max + 0.01m });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertUnchangedAsync(user);
    }

    [Fact]
    public async Task SetBrokerPpc_NoItems_Returns400()
    {
        var user = await api.CreateUserAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(user)).StatusCode);
    }

    [Fact]
    public async Task SetBrokerPpc_SameHoldingTwice_Returns400()
    {
        var (user, holding) = await ArrangeAsync();

        var response = await PutAsync(user,
            new { holdingId = holding.Id, averageCostUsd = 1.5m },
            new { holdingId = holding.Id, averageCostUsd = 1.4m });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertUnchangedAsync(user);
    }

    [Fact]
    public async Task SetBrokerPpc_NoUnits_Returns400()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var response = await PutAsync(user, new { holdingId = holding.Id, averageCostUsd = 1m });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task SetBrokerPpc_OneInvalid_SavesNoneOfThem()
    {
        var (user, holding) = await ArrangeAsync();
        var group = (await user.GetPortfolioAsync()).Groups.Single();
        var other = await user.CreateHoldingAsync(group.Id);
        await user.TradeAsync(other.Id, "Buy", 1, 1000, date: D1);

        var response = await PutAsync(user,
            new { holdingId = other.Id, averageCostUsd = 1.1m },
            new { holdingId = holding.Id, averageCostUsd = 1.5m, quantity = 14m });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var portfolio = await user.GetPortfolioAsync();
        Assert.Equal(1m, portfolio.Groups.Single().Holdings.Single(h => h.Id == other.Id).AverageCostUsd);
    }

    // ---- Isolation and auth ----

    [Fact]
    public async Task SetBrokerPpc_HoldingOfAnotherUser_Returns404AndChangesNothing()
    {
        var (owner, holding) = await ArrangeAsync();
        var intruder = await api.CreateUserAsync();

        var response = await PutAsync(intruder, new { holdingId = holding.Id, averageCostUsd = 1.5m });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await AssertUnchangedAsync(owner);
    }

    [Fact]
    public async Task SetBrokerPpc_WithoutToken_Returns401()
    {
        var response = await api.CreateClient().PutJson($"{Base}/broker-ppc",
            new { items = new[] { new { holdingId = Guid.NewGuid(), averageCostUsd = 1m } } });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ---- MCP: same rules, by ticker or broker symbol ----

    private sealed class FixedUser(Guid userId) : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString())], "test")),
        };
    }

    private async Task<object> CallToolAsync(Guid userId, string ticker, decimal ppc, decimal quantity)
    {
        await using var db = api.CreateDbContext();
        var tools = new InvestmentTools(new InvestmentService(db, TimeProvider.System), new FixedUser(userId), TimeProvider.System);
        return await tools.SetBrokerPpc([new InvestmentTools.BrokerPpcInput { Ticker = ticker, AverageCostUsd = ppc, Quantity = quantity }]);
    }

    [Fact]
    public async Task SetBrokerPpcTool_ByBrokerSymbol_Adjusts()
    {
        var (user, _) = await ArrangeAsync(marketSymbol: "SPYD");

        var result = await CallToolAsync(user.Id, "spyd", 1.5m, 15m);

        Assert.IsType<InvestmentPortfolioDto>(result);
        Assert.Equal(1.5m, (await HoldingAsync(user)).AverageCostUsd);
    }

    [Fact]
    public async Task SetBrokerPpcTool_QuantityMismatch_RejectedLikeRest()
    {
        var (user, holding) = await ArrangeAsync();

        var result = await CallToolAsync(user.Id, holding.Ticker, 1.5m, 14m);

        Assert.StartsWith("Validation error:", Assert.IsType<string>(result));
        await AssertUnchangedAsync(user);
    }

    [Fact]
    public async Task SetBrokerPpcTool_TickerOfAnotherUser_NotFound()
    {
        var (owner, holding) = await ArrangeAsync();
        var intruder = await api.CreateUserAsync();

        var result = await CallToolAsync(intruder.Id, holding.Ticker, 1.5m, 15m);

        Assert.StartsWith("Not found:", Assert.IsType<string>(result));
        await AssertUnchangedAsync(owner);
    }
}
