using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using api.DTOs;
using api.Mcp;
using api.Models.Enums;
using api.Services;
using api.Tests.Integration.Infrastructure;
using api.Tests.Integration.OAuth;
using Microsoft.AspNetCore.Http;
using static api.Tests.Integration.Investments.InvestmentApi;

namespace api.Tests.Integration.Investments;

// The investments MCP tools address holdings and groups by ticker and name inside the
// caller's own portfolio, so another user's data must be unreachable through them; and
// fetching quotes (which needs the IOL password) is web-only.
[Collection(ApiCollection.Name)]
public class InvestmentMcpTests(ApiFactory api)
{
    private sealed class FixedUser(Guid userId) : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString())], "test")),
        };
    }

    // Tools for `userId` on a fresh DbContext. Dispose the context with the returned handle.
    private (InvestmentTools Tools, IAsyncDisposable Db) ToolsFor(Guid userId)
    {
        var db = api.CreateDbContext();
        return (new InvestmentTools(new InvestmentService(db, TimeProvider.System), new FixedUser(userId), TimeProvider.System), db);
    }

    private async Task<(TestUser Owner, InvestmentHoldingDto Holding)> CreateOwnerAsync()
    {
        var owner = await api.CreateUserAsync();
        await owner.SetPortfolioAsync(1000);
        var group = await owner.CreateGroupAsync("Acciones del dueño");
        var holding = await owner.CreateHoldingAsync(group.Id, ticker: "OWNED", priceArs: 2000, targetPercent: 30);
        await owner.TradeAsync(holding.Id, "Buy", 3, 1000);
        return (owner, holding);
    }

    private static async Task AssertOwnerUntouchedAsync(TestUser owner)
    {
        var portfolio = await owner.GetPortfolioAsync();
        var holding = portfolio.Groups.Single().Holdings.Single();
        Assert.Equal("OWNED", holding.Ticker);
        Assert.Equal(2000m, holding.PriceArs);
        Assert.Equal(30m, holding.TargetPercent);
        Assert.Equal(3m, holding.Quantity);
        Assert.Equal(1000m, portfolio.UsdRate);
        var activity = await owner.GetActivityAsync();
        Assert.Single(activity.Trades);
        Assert.Empty(activity.Incomes);
    }

    private static void AssertNotFound(object result) =>
        Assert.StartsWith("Not found", Assert.IsType<string>(result));

    // ---- Tools over the real /mcp endpoint ----

    private static async Task<JsonNode> McpCallAsync(HttpClient client, string? sessionId, string method, object? @params, int id)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { jsonrpc = "2.0", id, method, @params }), Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        if (sessionId != null)
            request.Headers.Add("Mcp-Session-Id", sessionId);
        var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync();
        var json = response.Content.Headers.ContentType?.MediaType == "text/event-stream"
            ? body.Split('\n').Last(l => l.StartsWith("data:"))["data:".Length..]
            : body;
        var node = JsonNode.Parse(json)!;
        if (method == "initialize")
            node["sessionId"] = response.Headers.TryGetValues("Mcp-Session-Id", out var values) ? values.First() : null;
        return node;
    }

    private static async Task<string?> McpInitializeAsync(HttpClient client)
    {
        var init = await McpCallAsync(client, null, "initialize", new
        {
            protocolVersion = "2025-06-18",
            capabilities = new { },
            clientInfo = new { name = "tests", version = "1.0" },
        }, 1);
        var sessionId = init["sessionId"]?.GetValue<string>();
        var notify = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent("""{"jsonrpc":"2.0","method":"notifications/initialized"}""", Encoding.UTF8, "application/json"),
        };
        notify.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        notify.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        if (sessionId != null)
            notify.Headers.Add("Mcp-Session-Id", sessionId);
        (await client.SendAsync(notify)).EnsureSuccessStatusCode();
        return sessionId;
    }

    [Fact]
    public async Task ToolsList_HasNoQuoteFetchingAndNoToolTakesAPassword()
    {
        var user = await api.CreateUserAsync();
        var mcp = await api.CreateMcpClientAsync(user);
        var session = await McpInitializeAsync(mcp);

        var list = await McpCallAsync(mcp, session, "tools/list", new { }, 2);

        var tools = list["result"]!["tools"]!.AsArray().Select(t => t!).ToList();
        var names = tools.Select(t => t["name"]!.GetValue<string>()).ToList();
        Assert.Contains("get_portfolio", names);
        Assert.Contains("update_investment_prices", names);
        Assert.DoesNotContain(names, n => n.Contains("iol", StringComparison.OrdinalIgnoreCase)
            || n.Contains("quote", StringComparison.OrdinalIgnoreCase)
            || n.Contains("cotiza", StringComparison.OrdinalIgnoreCase)
            || n.Contains("fetch", StringComparison.OrdinalIgnoreCase));
        foreach (var tool in tools)
        {
            var properties = tool["inputSchema"]?["properties"]?.AsObject().Select(p => p.Key) ?? [];
            Assert.DoesNotContain(properties, p => p.Contains("password", StringComparison.OrdinalIgnoreCase)
                || p.Contains("username", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public async Task ToolsCall_RecordTradeOnOtherUsersTicker_ReturnsNotFound()
    {
        var (owner, _) = await CreateOwnerAsync();
        var intruder = await api.CreateUserAsync();
        var mcp = await api.CreateMcpClientAsync(intruder);
        var session = await McpInitializeAsync(mcp);

        var call = await McpCallAsync(mcp, session, "tools/call", new
        {
            name = "record_trade",
            arguments = new { ticker = "OWNED", type = "Sell", quantity = 3, priceArs = 1, usdRate = 1000 },
        }, 3);

        var text = call["result"]!["content"]![0]!["text"]!.GetValue<string>();
        Assert.StartsWith("Not found", text);
        Assert.EndsWith("Existing: .", text);
        await AssertOwnerUntouchedAsync(owner);
    }

    // ---- Tools called directly, as each user ----

    [Fact]
    public async Task GetPortfolio_OtherUser_DoesNotSeeTheOwnersHoldings()
    {
        var (owner, _) = await CreateOwnerAsync();
        var intruder = await api.CreateUserAsync();
        var (tools, db) = ToolsFor(intruder.Id);
        await using var _ = db;

        var portfolio = Assert.IsType<InvestmentPortfolioDto>(await tools.GetPortfolio());
        var history = Assert.IsType<List<InvestmentSnapshotDto>>(await tools.GetPortfolioHistory());
        var activity = Assert.IsType<InvestmentActivityDto>(await tools.ListInvestmentActivity());

        Assert.Empty(portfolio.Groups);
        Assert.Empty(history);
        Assert.Empty(activity.Trades);
        await AssertOwnerUntouchedAsync(owner);
    }

    [Fact]
    public async Task RecordTrade_OtherUsersTicker_ReturnsNotFoundWithoutLeakingTheirTickers()
    {
        var (owner, _) = await CreateOwnerAsync();
        var intruder = await api.CreateUserAsync();
        var (tools, db) = ToolsFor(intruder.Id);
        await using var _ = db;

        var result = await tools.RecordTrade("OWNED", InvestmentTradeType.Sell, 3, 1, usdRate: 1000);

        AssertNotFound(result);
        // The "Existing:" list is the caller's own tickers: empty here.
        Assert.EndsWith("Existing: .", (string)result);
        await AssertOwnerUntouchedAsync(owner);
    }

    [Fact]
    public async Task RecordIncome_OtherUsersTicker_ReturnsNotFound()
    {
        var (owner, _) = await CreateOwnerAsync();
        var intruder = await api.CreateUserAsync();
        var (tools, db) = ToolsFor(intruder.Id);
        await using var _ = db;

        AssertNotFound(await tools.RecordIncome("OWNED", InvestmentIncomeType.Dividend, 100));
        await AssertOwnerUntouchedAsync(owner);
    }

    [Fact]
    public async Task UpdateInvestmentPrices_OtherUsersTicker_ReturnsNotFound()
    {
        var (owner, _) = await CreateOwnerAsync();
        var intruder = await api.CreateUserAsync();
        await intruder.SetPortfolioAsync(1000);
        var (tools, db) = ToolsFor(intruder.Id);
        await using var _ = db;

        AssertNotFound(await tools.UpdateInvestmentPrices(new() { ["OWNED"] = 1 }, usdRate: 1));
        await AssertOwnerUntouchedAsync(owner);
        Assert.Equal(1000m, (await intruder.GetPortfolioAsync()).UsdRate);
    }

    [Fact]
    public async Task ListInvestmentActivity_OtherUsersTicker_ReturnsNotFound()
    {
        await CreateOwnerAsync();
        var intruder = await api.CreateUserAsync();
        var (tools, db) = ToolsFor(intruder.Id);
        await using var _ = db;

        AssertNotFound(await tools.ListInvestmentActivity("OWNED"));
    }

    [Fact]
    public async Task SaveInvestment_InOtherUsersGroup_ReturnsNotFound()
    {
        var (owner, _) = await CreateOwnerAsync();
        var intruder = await api.CreateUserAsync();
        var (tools, db) = ToolsFor(intruder.Id);
        await using var _ = db;

        AssertNotFound(await tools.SaveInvestment("NEW", group: "Acciones del dueño", priceArs: 1));
        await AssertOwnerUntouchedAsync(owner);
    }

    [Fact]
    public async Task SaveInvestment_SameTickerAsOtherUser_CreatesItsOwnWithoutTouchingTheirs()
    {
        var (owner, _) = await CreateOwnerAsync();
        var intruder = await api.CreateUserAsync();
        await intruder.CreateGroupAsync("Mine");
        var (tools, db) = ToolsFor(intruder.Id);
        await using var _ = db;

        var created = Assert.IsType<InvestmentHoldingDto>(
            await tools.SaveInvestment("OWNED", group: "Mine", priceArs: 1, targetPercent: 99));

        Assert.Equal(0m, created.Quantity);
        Assert.Equal(99m, created.TargetPercent);
        await AssertOwnerUntouchedAsync(owner);
    }

    [Fact]
    public async Task SetPortfolioAndCreateGroup_ChangeOnlyTheCaller()
    {
        var (owner, _) = await CreateOwnerAsync();
        var intruder = await api.CreateUserAsync();
        var (tools, db) = ToolsFor(intruder.Id);
        await using var _ = db;

        Assert.IsType<InvestmentPortfolioDto>(await tools.SetPortfolio(targetAmountUsd: 1, usdRate: 1));
        Assert.IsType<InvestmentGroupDto>(await tools.CreateInvestmentGroup("Acciones del dueño"));

        await AssertOwnerUntouchedAsync(owner);
        Assert.Single((await intruder.GetPortfolioAsync()).Groups);
    }

    [Fact]
    public async Task SimulateContribution_OtherUser_IgnoresTheOwnersHoldings()
    {
        await CreateOwnerAsync();
        var intruder = await api.CreateUserAsync();
        await intruder.SetPortfolioAsync(1000);
        var (tools, db) = ToolsFor(intruder.Id);
        await using var _ = db;

        var plan = Assert.IsType<ContributionPlanDto>(await tools.SimulateContribution(100));

        Assert.Empty(plan.Lines);
    }

    // ---- Validation through the tools ----

    [Fact]
    public async Task RecordTrade_PastDateWithoutRate_ReturnsValidationError()
    {
        var user = await api.CreateUserAsync();
        await user.CreateGroupAndHoldingAsync();
        var ticker = (await user.GetPortfolioAsync()).Groups.Single().Holdings.Single().Ticker;
        var (tools, db) = ToolsFor(user.Id);
        await using var _ = db;

        var result = await tools.RecordTrade(ticker, InvestmentTradeType.Buy, 1, 1000, date: TodayAr.AddDays(-3));

        Assert.StartsWith("Validation error", Assert.IsType<string>(result));
    }

    [Fact]
    public async Task RecordTrade_TodayWithoutRate_UsesThePortfolioRate()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync(usdRate: 1250);
        var (tools, db) = ToolsFor(user.Id);
        await using var _ = db;

        var updated = Assert.IsType<InvestmentHoldingDto>(
            await tools.RecordTrade(holding.Ticker.ToLowerInvariant(), InvestmentTradeType.Buy, 2, 2500));

        Assert.Equal(2m, updated.Quantity);
        Assert.Equal(1250m, (await user.GetActivityAsync(holding.Id)).Trades.Single().UsdRate);
    }

    [Fact]
    public async Task RecordTrade_SellMoreThanHeld_ReturnsValidationError()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();
        var (tools, db) = ToolsFor(user.Id);
        await using var _ = db;

        var result = await tools.RecordTrade(holding.Ticker, InvestmentTradeType.Sell, 1, 1000);

        Assert.StartsWith("Validation error", Assert.IsType<string>(result));
    }

    [Fact]
    public async Task UpdateInvestmentPrices_NothingToUpdate_ReturnsValidationError()
    {
        var user = await api.CreateUserAsync();
        var (tools, db) = ToolsFor(user.Id);
        await using var _ = db;

        var result = await tools.UpdateInvestmentPrices(new());

        Assert.StartsWith("Validation error", Assert.IsType<string>(result));
    }

    [Fact]
    public async Task SaveInvestment_NewWithoutGroupOrPrice_ReturnsValidationError()
    {
        var user = await api.CreateUserAsync();
        await user.CreateGroupAsync("G");
        var (tools, db) = ToolsFor(user.Id);
        await using var _ = db;

        Assert.StartsWith("Validation error", Assert.IsType<string>(await tools.SaveInvestment("NEW1", priceArs: 1)));
        Assert.StartsWith("Validation error", Assert.IsType<string>(await tools.SaveInvestment("NEW1", group: "G")));
    }

    [Fact]
    public async Task SaveInvestment_ExistingTicker_UpdatesKeepingOmittedFields()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();
        var holding = await user.CreateHoldingAsync(group.Id, ticker: "KEEP", priceArs: 500, targetPercent: 12, marketSymbol: "KP");
        var (tools, db) = ToolsFor(user.Id);
        await using var _ = db;

        var updated = Assert.IsType<InvestmentHoldingDto>(await tools.SaveInvestment("keep", targetPercent: 20));

        Assert.Equal(holding.Id, updated.Id);
        Assert.Equal(20m, updated.TargetPercent);
        Assert.Equal(500m, updated.PriceArs);
        Assert.Equal("KP", updated.MarketSymbol);
        Assert.Equal(group.Id, updated.GroupId);
    }
    // ---- Deleting trades and income ----

    [Fact]
    public async Task ToolsList_DeleteToolsAreMarkedDestructive()
    {
        var user = await api.CreateUserAsync();
        var mcp = await api.CreateMcpClientAsync(user);
        var session = await McpInitializeAsync(mcp);

        var list = await McpCallAsync(mcp, session, "tools/list", new { }, 2);

        var tools = list["result"]!["tools"]!.AsArray().Select(t => t!).ToList();
        foreach (var name in new[] { "delete_investment_trade", "delete_investment_income" })
        {
            var tool = tools.Single(t => t["name"]!.GetValue<string>() == name);
            Assert.True(tool["annotations"]!["destructiveHint"]!.GetValue<bool>());
        }
    }

    [Fact]
    public async Task DeleteInvestmentTrade_RecalculatesTheHoldingFromTheRemainingTrades()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync(usdRate: 1000);
        await user.TradeAsync(holding.Id, "Buy", 2, 1000);
        await user.TradeAsync(holding.Id, "Buy", 2, 3000);
        var (tools, db) = ToolsFor(user.Id);
        await using var _ = db;
        var activity = Assert.IsType<InvestmentActivityDto>(await tools.ListInvestmentActivity(holding.Ticker));
        var expensive = activity.Trades.Single(t => t.PriceArs == 3000);

        var updated = Assert.IsType<InvestmentHoldingDto>(await tools.DeleteInvestmentTrade(expensive.Id));

        Assert.Equal(holding.Id, updated.Id);
        Assert.Equal(2m, updated.Quantity);
        Assert.Equal(1m, updated.AverageCostUsd);
        var remaining = Assert.Single((await user.GetActivityAsync(holding.Id)).Trades);
        Assert.Equal(1000m, remaining.PriceArs);
    }

    [Fact]
    public async Task DeleteInvestmentTrade_BuyNeededByALaterSell_ReturnsValidationErrorAndKeepsIt()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync(usdRate: 1000);
        await user.TradeAsync(holding.Id, "Buy", 2, 1000);
        await user.TradeAsync(holding.Id, "Sell", 1, 1500);
        var buy = (await user.GetActivityAsync(holding.Id)).Trades.Single(t => t.Type == InvestmentTradeType.Buy);
        var (tools, db) = ToolsFor(user.Id);
        await using var _ = db;

        var result = await tools.DeleteInvestmentTrade(buy.Id);

        Assert.StartsWith("Validation error", Assert.IsType<string>(result));
        Assert.Equal(2, (await user.GetActivityAsync(holding.Id)).Trades.Count);
        Assert.Equal(1m, (await user.GetPortfolioAsync()).Groups.Single().Holdings.Single().Quantity);
    }

    [Fact]
    public async Task DeleteInvestmentIncome_StopsCountingTowardTheReturn()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();
        await user.PostIncomeAsync(holding.Id, 5, type: "Coupon");
        await user.PostIncomeAsync(holding.Id, 2, type: "Dividend");
        var (tools, db) = ToolsFor(user.Id);
        await using var _ = db;
        var activity = Assert.IsType<InvestmentActivityDto>(await tools.ListInvestmentActivity(holding.Ticker));
        var coupon = activity.Incomes.Single(i => i.Type == InvestmentIncomeType.Coupon);

        var updated = Assert.IsType<InvestmentHoldingDto>(await tools.DeleteInvestmentIncome(coupon.Id));

        Assert.Equal(2m, updated.IncomeUsd);
        var remaining = Assert.Single((await user.GetActivityAsync(holding.Id)).Incomes);
        Assert.Equal(InvestmentIncomeType.Dividend, remaining.Type);
    }

    [Fact]
    public async Task DeleteInvestmentTradeAndIncome_UnknownId_ReturnNotFound()
    {
        var user = await api.CreateUserAsync();
        var (tools, db) = ToolsFor(user.Id);
        await using var _ = db;

        AssertNotFound(await tools.DeleteInvestmentTrade(Guid.NewGuid()));
        AssertNotFound(await tools.DeleteInvestmentIncome(Guid.NewGuid()));
    }

    [Fact]
    public async Task DeleteInvestmentTrade_OtherUsersTrade_ReturnsNotFound()
    {
        var (owner, holding) = await CreateOwnerAsync();
        var trade = (await owner.GetActivityAsync(holding.Id)).Trades.Single();
        var intruder = await api.CreateUserAsync();
        var (tools, db) = ToolsFor(intruder.Id);
        await using var _ = db;

        AssertNotFound(await tools.DeleteInvestmentTrade(trade.Id));
        await AssertOwnerUntouchedAsync(owner);
    }

    [Fact]
    public async Task DeleteInvestmentIncome_OtherUsersIncome_ReturnsNotFound()
    {
        var (owner, holding) = await CreateOwnerAsync();
        await owner.PostIncomeAsync(holding.Id, 3);
        var income = (await owner.GetActivityAsync(holding.Id)).Incomes.Single();
        var intruder = await api.CreateUserAsync();
        var (tools, db) = ToolsFor(intruder.Id);
        await using var _ = db;

        AssertNotFound(await tools.DeleteInvestmentIncome(income.Id));
        Assert.Single((await owner.GetActivityAsync(holding.Id)).Incomes);
        Assert.Equal(3m, (await owner.GetPortfolioAsync()).IncomeUsd);
    }
}
