using System.Net;
using api.DTOs;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static api.Tests.Integration.Investments.InvestmentApi;

namespace api.Tests.Integration.Investments;

[Collection(ApiCollection.Name)]
public class HoldingTests(ApiFactory api)
{
    [Fact]
    public async Task CreateHolding_Valid_NormalizesTickerAndSymbol()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000, targetAmountUsd: 10_000);
        var group = await user.CreateGroupAsync();

        var response = await user.PostHoldingAsync(group.Id, " sp500 ", priceArs: 25_000, targetPercent: 8.75m,
            marketSymbol: " spy ", autoPrice: false);

        var holding = await response.ReadData<InvestmentHoldingDto>();
        Assert.Equal("SP500", holding.Ticker);
        Assert.Equal("SPY", holding.MarketSymbol);
        Assert.False(holding.AutoPrice);
        Assert.Equal(8.75m, holding.TargetPercent);
        Assert.Equal(875m, holding.TargetAmountUsd);
        Assert.Equal(25m, holding.PriceUsd);
        Assert.Equal(0, holding.Quantity);
        Assert.Equal(group.Id, holding.GroupId);
    }

    [Fact]
    public async Task CreateHolding_EmptySymbol_StoresNull()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();

        var holding = await user.CreateHoldingAsync(group.Id, marketSymbol: "   ");

        Assert.Null(holding.MarketSymbol);
    }

    [Fact]
    public async Task CreateHolding_AutoPriceOmitted_DefaultsToTrue()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();

        var response = await user.Client.PostJson($"{Base}/holdings",
            new { groupId = group.Id, ticker = "GGAL", priceArs = 1, targetPercent = 1 });

        Assert.True((await response.ReadData<InvestmentHoldingDto>()).AutoPrice);
    }

    [Fact]
    public async Task CreateHolding_WithInitialBuy_SetsQuantityAndPpc()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();

        var holding = await user.CreateHoldingAsync(group.Id, priceArs: 12_000,
            initialTrade: new { type = "Buy", quantity = 10, priceArs = 10_000, usdRate = 1000, feeArs = 1000 });

        Assert.Equal(10m, holding.Quantity);
        Assert.Equal(10m, holding.AverageCostUsd); // the fee goes apart
        Assert.Equal(101m, holding.InvestedUsd);
        Assert.Equal(1m, holding.FeesUsd);
        var trade = Assert.Single((await user.GetActivityAsync(holding.Id)).Trades);
        Assert.Equal(global::api.Models.Enums.InvestmentTradeType.Buy, trade.Type);
    }

    [Fact]
    public async Task CreateHolding_InitialSell_Returns400AndCreatesNothing()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();

        var response = await user.PostHoldingAsync(group.Id, "SELL1",
            initialTrade: new { type = "Sell", quantity = 1, priceArs = 1, usdRate = 1000 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty((await user.GetPortfolioAsync()).Groups.Single().Holdings);
    }

    [Fact]
    public async Task CreateHolding_InitialTradeInTheFuture_Returns400()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();

        var response = await user.PostHoldingAsync(group.Id, "FUT1",
            initialTrade: new { type = "Buy", quantity = 1, priceArs = 1, usdRate = 1000, date = TodayAr.AddDays(1) });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty((await user.GetPortfolioAsync()).Groups.Single().Holdings);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTU")] // 21 chars
    public async Task CreateHolding_InvalidTicker_Returns400(string ticker)
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();

        var response = await user.PostHoldingAsync(group.Id, ticker);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateHolding_Ticker20Chars_IsAccepted()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();

        var response = await user.PostHoldingAsync(group.Id, new string('A', 20));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("SP Y")]
    [InlineData("SPY/../X")]
    [InlineData("SPY?x=1")]
    [InlineData("ÑANDU")]
    [InlineData("A%2F")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTU")]
    public async Task CreateHolding_InvalidMarketSymbol_Returns400(string symbol)
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();

        var response = await user.PostHoldingAsync(group.Id, "OK1", marketSymbol: symbol);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty((await user.GetPortfolioAsync()).Groups.Single().Holdings);
    }

    [Theory]
    [InlineData("BRK.B")]
    [InlineData("YPFD-D")]
    [InlineData("al30d")]
    public async Task CreateHolding_SymbolWithDotsDashesDigits_IsAccepted(string symbol)
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();

        var holding = await user.CreateHoldingAsync(group.Id, marketSymbol: symbol);

        Assert.Equal(symbol.ToUpperInvariant(), holding.MarketSymbol);
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(100.01)]
    [InlineData(-100)]
    [InlineData(1000)]
    public async Task CreateHolding_TargetPercentOutOfRange_Returns400(decimal targetPercent)
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();

        var response = await user.PostHoldingAsync(group.Id, "PCT", targetPercent: targetPercent);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public async Task CreateHolding_TargetPercentAtTheEdges_IsAccepted(decimal targetPercent)
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();

        var response = await user.PostHoldingAsync(group.Id, "EDGE", targetPercent: targetPercent);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task CreateHolding_NegativePrice_Returns400()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();

        var response = await user.PostHoldingAsync(group.Id, "NEG", priceArs: -1);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateHolding_UnknownGroup_Returns400()
    {
        var user = await api.CreateUserAsync();

        var response = await user.PostHoldingAsync(Guid.NewGuid(), "NOGRP");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateHolding_DuplicateTickerIgnoringCase_Returns409()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, ticker: "GGAL");

        var response = await user.PostHoldingAsync(group.Id, "ggal");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task CreateHolding_TickerAnotherUserHas_IsAccepted()
    {
        var owner = await api.CreateUserAsync();
        var other = await api.CreateUserAsync();
        await owner.CreateHoldingAsync((await owner.CreateGroupAsync()).Id, ticker: "GGAL");

        var response = await other.PostHoldingAsync((await other.CreateGroupAsync()).Id, "GGAL");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task CreateHolding_At200Holdings_Returns400()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();
        await AddHoldingsDirectlyAsync(api, user.Id, group.Id, 200);

        var response = await user.PostHoldingAsync(group.Id, "ONEMORE");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.Equal(200, await db.InvestmentHoldings.CountAsync(h => h.UserId == user.Id));
    }

    [Fact]
    public async Task CreateHolding_At199Holdings_IsAccepted()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();
        await AddHoldingsDirectlyAsync(api, user.Id, group.Id, 199);

        var response = await user.PostHoldingAsync(group.Id, "LAST");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task UpdateHolding_Valid_ChangesFieldsButNotQuantity()
    {
        var user = await api.CreateUserAsync();
        var (group, holding) = await user.CreateGroupAndHoldingAsync(priceArs: 1000);
        await user.TradeAsync(holding.Id, "Buy", 3, 1000);
        var other = await user.CreateGroupAsync();

        var response = await user.Client.PutJson($"{Base}/holdings/{holding.Id}", new
        {
            groupId = other.Id, ticker = "renamed", priceArs = 1500m, targetPercent = 25m, marketSymbol = "RNM", autoPrice = false,
        });

        var updated = await response.ReadData<InvestmentHoldingDto>();
        Assert.Equal("RENAMED", updated.Ticker);
        Assert.Equal(other.Id, updated.GroupId);
        Assert.Equal(1500m, updated.PriceArs);
        Assert.Equal(1000m, updated.PreviousPriceArs);
        Assert.Equal(25m, updated.TargetPercent);
        Assert.Equal("RNM", updated.MarketSymbol);
        Assert.False(updated.AutoPrice);
        Assert.Equal(3m, updated.Quantity);
    }

    [Fact]
    public async Task UpdateHolding_SamePrice_KeepsPriceHistory()
    {
        var user = await api.CreateUserAsync();
        var (group, holding) = await user.CreateGroupAndHoldingAsync(priceArs: 1000);

        var updated = await (await user.Client.PutJson($"{Base}/holdings/{holding.Id}", new
        {
            groupId = group.Id, ticker = holding.Ticker, priceArs = 1000m, targetPercent = 50m,
        })).ReadData<InvestmentHoldingDto>();

        Assert.Null(updated.PreviousPriceArs);
        Assert.Equal(holding.PriceUpdatedAt, updated.PriceUpdatedAt, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task UpdateHolding_TickerOfAnotherHolding_Returns409()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, ticker: "AAA");
        var b = await user.CreateHoldingAsync(group.Id, ticker: "BBB");

        var response = await user.Client.PutJson($"{Base}/holdings/{b.Id}",
            new { groupId = group.Id, ticker = "aaa", priceArs = 1, targetPercent = 1 });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Theory]
    [InlineData(101, 1, "OK")]
    [InlineData(-1, 1, "OK")]
    [InlineData(10, -1, "OK")]
    [InlineData(10, 1, "BAD SYMBOL")]
    public async Task UpdateHolding_InvalidValues_Returns400AndChangesNothing(decimal targetPercent, decimal priceArs, string symbol)
    {
        var user = await api.CreateUserAsync();
        var (group, holding) = await user.CreateGroupAndHoldingAsync(priceArs: 1000);

        var response = await user.Client.PutJson($"{Base}/holdings/{holding.Id}",
            new { groupId = group.Id, ticker = holding.Ticker, priceArs, targetPercent, marketSymbol = symbol });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var stored = (await user.GetPortfolioAsync()).Groups.Single().Holdings.Single();
        Assert.Equal(holding.TargetPercent, stored.TargetPercent);
        Assert.Equal(1000m, stored.PriceArs);
        Assert.Null(stored.MarketSymbol);
    }

    [Fact]
    public async Task UpdateHolding_UnknownGroup_Returns400()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var response = await user.Client.PutJson($"{Base}/holdings/{holding.Id}",
            new { groupId = Guid.NewGuid(), ticker = holding.Ticker, priceArs = 1, targetPercent = 1 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UpdateHolding_Unknown_Returns404()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();

        var response = await user.Client.PutJson($"{Base}/holdings/{Guid.NewGuid()}",
            new { groupId = group.Id, ticker = "X", priceArs = 1, targetPercent = 1 });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task DeleteHolding_WithTradesAndIncome_RemovesEverything()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();
        await user.TradeAsync(holding.Id, "Buy", 2, 1000);
        Assert.Equal(HttpStatusCode.OK, (await user.PostIncomeAsync(holding.Id, 5)).StatusCode);

        var response = await user.Client.DeleteAsync($"{Base}/holdings/{holding.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty((await user.GetPortfolioAsync()).Groups.Single().Holdings);
        await using var db = api.CreateDbContext();
        Assert.False(await db.InvestmentTrades.AnyAsync(t => t.HoldingId == holding.Id));
        Assert.False(await db.InvestmentIncomes.AnyAsync(i => i.HoldingId == holding.Id));
    }

    [Fact]
    public async Task DeleteHolding_Unknown_Returns404()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.DeleteAsync($"{Base}/holdings/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task DeleteHolding_ThenSameTicker_CanBeCreatedAgain()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();
        var holding = await user.CreateHoldingAsync(group.Id, ticker: "AGAIN");
        await user.Client.DeleteAsync($"{Base}/holdings/{holding.Id}");

        var response = await user.PostHoldingAsync(group.Id, "AGAIN");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
