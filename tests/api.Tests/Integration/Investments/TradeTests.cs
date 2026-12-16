using System.Net;
using api.DTOs;
using api.Models;
using api.Models.Enums;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static api.Tests.Integration.Investments.InvestmentApi;

namespace api.Tests.Integration.Investments;

// Recalculate's arithmetic has unit tests; these check the endpoints around it: what's
// stored, what's rejected and that the holding is recomputed after each change.
[Collection(ApiCollection.Name)]
public class TradeTests(ApiFactory api)
{
    [Fact]
    public async Task AddTrade_Buy_StoresTradeInUsdAndUpdatesHolding()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync(usdRate: 1000, priceArs: 12_000);

        var updated = await user.TradeAsync(holding.Id, "Buy", 4, priceArs: 10_000, usdRate: 1250, feeArs: 500,
            date: TodayAr.AddDays(-10));

        Assert.Equal(4m, updated.Quantity);
        Assert.Equal(8m, updated.AverageCostUsd); // the fee isn't part of the PPC
        Assert.Equal(32.4m, updated.InvestedUsd);
        Assert.Equal(0.4m, updated.FeesUsd);
        var trade = Assert.Single((await user.GetActivityAsync(holding.Id)).Trades);
        Assert.Equal(TodayAr.AddDays(-10), trade.Date);
        Assert.Equal(InvestmentTradeType.Buy, trade.Type);
        Assert.Equal(10_000m, trade.PriceArs);
        Assert.Equal(1250m, trade.UsdRate);
        Assert.Equal(8m, trade.PriceUsd);
        Assert.Equal(0.4m, trade.FeeUsd);
        Assert.Equal(holding.Ticker, trade.Ticker);
        Assert.False(trade.IsInitial);
    }

    // The fees leave the PPC and the gains alone and come off the total return, which ends up
    // the same as when they were part of the PPC: 10 unrealized + 10 realized - 1.5 = 18.5.
    [Fact]
    public async Task Fees_AreSubtractedFromTheTotalReturnOnly()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync(usdRate: 1000, priceArs: 12_000);
        await user.TradeAsync(holding.Id, "Buy", 10, 10_000, feeArs: 1000, date: TodayAr.AddDays(-10));

        var updated = await user.TradeAsync(holding.Id, "Sell", 5, 12_000, feeArs: 500, date: TodayAr.AddDays(-5));

        Assert.Equal(10m, updated.AverageCostUsd);
        Assert.Equal(50m, updated.CostUsd);
        Assert.Equal(10m, updated.GainUsd); // 60 - 50
        Assert.Equal(10m, updated.RealizedGainUsd); // 5 × 12 - 5 × 10
        Assert.Equal(1.5m, updated.FeesUsd);
        Assert.Equal(101m, updated.InvestedUsd);
        Assert.Equal(18.5m, updated.TotalReturnUsd);
        var portfolio = await user.GetPortfolioAsync();
        Assert.Equal(1.5m, portfolio.FeesUsd);
        Assert.Equal(1.5m, portfolio.Groups.Single().FeesUsd);
        Assert.Equal(18.5m, portfolio.TotalReturnUsd);
        await using var db = api.CreateDbContext();
        var snapshot = await db.InvestmentSnapshots.SingleAsync(x => x.UserId == user.Id && x.Date == TodayAr);
        Assert.Equal(1.5m, snapshot.FeesUsd);
        Assert.Equal(50m, snapshot.CostUsd);
    }

    [Fact]
    public async Task AddTrade_NoDate_UsesTodayInArgentina()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        await user.TradeAsync(holding.Id, "Buy", 1, 1000);

        Assert.Equal(TodayAr, Assert.Single((await user.GetActivityAsync(holding.Id)).Trades).Date);
    }

    [Fact]
    public async Task AddTrade_PartialSell_KeepsPpcAndBooksRealizedGain()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync(usdRate: 1000);
        await user.TradeAsync(holding.Id, "Buy", 10, 1000, usdRate: 1000, date: TodayAr.AddDays(-5));

        var updated = await user.TradeAsync(holding.Id, "Sell", 4, 2000, usdRate: 1000);

        Assert.Equal(6m, updated.Quantity);
        Assert.Equal(1m, updated.AverageCostUsd);
        Assert.Equal(4m, updated.RealizedGainUsd);
        Assert.Equal(10m, updated.InvestedUsd);
    }

    [Fact]
    public async Task AddTrade_SellMoreThanHeld_Returns400AndStoresNothing()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();
        await user.TradeAsync(holding.Id, "Buy", 2, 1000);

        var response = await user.PostTradeAsync(holding.Id, "Sell", 2.0001m, 1000);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Single((await user.GetActivityAsync(holding.Id)).Trades);
        Assert.Equal(2m, (await user.GetPortfolioAsync()).Groups.Single().Holdings.Single().Quantity);
    }

    [Fact]
    public async Task AddTrade_SellWithNothingHeld_Returns400()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var response = await user.PostTradeAsync(holding.Id, "Sell", 1, 1000);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AddTrade_SellDatedBeforeTheBuy_Returns400()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();
        await user.TradeAsync(holding.Id, "Buy", 5, 1000, date: TodayAr.AddDays(-1));

        var response = await user.PostTradeAsync(holding.Id, "Sell", 1, 1000, date: TodayAr.AddDays(-2));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AddTrade_SellEverything_LeavesQuantityAndPpcAtZero()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();
        await user.TradeAsync(holding.Id, "Buy", 3, 1000);

        var updated = await user.TradeAsync(holding.Id, "Sell", 3, 1500);

        Assert.Equal(0m, updated.Quantity);
        Assert.Equal(0m, updated.AverageCostUsd);
        Assert.Equal(1.5m, updated.RealizedGainUsd);
    }

    [Fact]
    public async Task AddTrade_FutureDate_Returns400()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var response = await user.PostTradeAsync(holding.Id, "Buy", 1, 1000, date: TodayAr.AddDays(1));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty((await user.GetActivityAsync(holding.Id)).Trades);
    }

    [Fact]
    public async Task AddTrade_FarFutureDate_Returns400()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var response = await user.PostTradeAsync(holding.Id, "Buy", 1, 1000, date: new DateOnly(9999, 12, 31));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(1999, 12, 31)]
    [InlineData(1, 1, 1)]
    public async Task AddTrade_DateBefore2000_Returns400(int year, int month, int day)
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var response = await user.PostTradeAsync(holding.Id, "Buy", 1, 1000, date: new DateOnly(year, month, day));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AddTrade_Year2000_IsAccepted()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var response = await user.PostTradeAsync(holding.Id, "Buy", 1, 1000, date: new DateOnly(2000, 1, 1));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData(0, 1000, 1000, 0)]
    [InlineData(-1, 1000, 1000, 0)]
    [InlineData(1, -1, 1000, 0)]
    [InlineData(1, 1000, 0, 0)]
    [InlineData(1, 1000, -1000, 0)]
    [InlineData(1, 1000, 1000, -1)]
    public async Task AddTrade_InvalidNumbers_Returns400(decimal quantity, decimal priceArs, decimal usdRate, decimal feeArs)
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var response = await user.PostTradeAsync(holding.Id, "Buy", quantity, priceArs, usdRate, feeArs);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty((await user.GetActivityAsync(holding.Id)).Trades);
    }

    [Fact]
    public async Task AddTrade_ZeroPrice_IsAccepted()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var updated = await user.TradeAsync(holding.Id, "Buy", 1, 0);

        Assert.Equal(1m, updated.Quantity);
        Assert.Equal(0m, updated.AverageCostUsd);
    }

    [Theory]
    [InlineData("Hold")]
    [InlineData("")]
    public async Task AddTrade_UnknownType_Returns400(string type)
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var response = await user.PostTradeAsync(holding.Id, type, 1, 1000);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AddTrade_TypeAsUndefinedNumber_Returns400()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var response = await user.Client.PostJson($"{Base}/trades",
            new { holdingId = holding.Id, type = 7, quantity = 1, priceArs = 1000, usdRate = 1000 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty((await user.GetActivityAsync(holding.Id)).Trades);
    }

    [Fact]
    public async Task AddTrade_UnknownHolding_Returns404()
    {
        var user = await api.CreateUserAsync();

        var response = await user.PostTradeAsync(Guid.NewGuid(), "Buy", 1, 1000);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task AddTrade_At2000Trades_Returns400()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();
        await AddTradesDirectlyAsync(user.Id, holding.Id, 2000);

        var response = await user.PostTradeAsync(holding.Id, "Buy", 1, 1000);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.Equal(2000, await db.InvestmentTrades.CountAsync(t => t.HoldingId == holding.Id));
    }

    [Fact]
    public async Task AddTrade_At1999Trades_IsAccepted()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();
        await AddTradesDirectlyAsync(user.Id, holding.Id, 1999);

        var updated = await user.TradeAsync(holding.Id, "Buy", 1, 1000);

        Assert.Equal(2000m, updated.Quantity);
    }

    [Fact]
    public async Task DeleteTrade_OneOfTwoBuys_RecalculatesPpc()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();
        await user.TradeAsync(holding.Id, "Buy", 1, 1000, date: TodayAr.AddDays(-2));
        var both = await user.TradeAsync(holding.Id, "Buy", 1, 3000, date: TodayAr.AddDays(-1));
        Assert.Equal(2m, both.AverageCostUsd);
        var expensive = (await user.GetActivityAsync(holding.Id)).Trades.Single(t => t.PriceArs == 3000);

        var response = await user.Client.DeleteAsync($"{Base}/trades/{expensive.Id}");

        var updated = await response.ReadData<InvestmentHoldingDto>();
        Assert.Equal(1m, updated.Quantity);
        Assert.Equal(1m, updated.AverageCostUsd);
        Assert.Equal(1m, updated.InvestedUsd);
        Assert.Single((await user.GetActivityAsync(holding.Id)).Trades);
    }

    [Fact]
    public async Task DeleteTrade_TheSell_RestoresQuantityAndClearsRealizedGain()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();
        await user.TradeAsync(holding.Id, "Buy", 4, 1000, date: TodayAr.AddDays(-1));
        await user.TradeAsync(holding.Id, "Sell", 1, 5000);
        var sell = (await user.GetActivityAsync(holding.Id)).Trades.Single(t => t.Type == InvestmentTradeType.Sell);

        var updated = await (await user.Client.DeleteAsync($"{Base}/trades/{sell.Id}")).ReadData<InvestmentHoldingDto>();

        Assert.Equal(4m, updated.Quantity);
        Assert.Equal(0m, updated.RealizedGainUsd);
    }

    [Fact]
    public async Task DeleteTrade_TheBuyBehindASell_Returns400AndKeepsIt()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();
        await user.TradeAsync(holding.Id, "Buy", 2, 1000, date: TodayAr.AddDays(-1));
        await user.TradeAsync(holding.Id, "Sell", 2, 1000);
        var buy = (await user.GetActivityAsync(holding.Id)).Trades.Single(t => t.Type == InvestmentTradeType.Buy);

        var response = await user.Client.DeleteAsync($"{Base}/trades/{buy.Id}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(2, (await user.GetActivityAsync(holding.Id)).Trades.Count);
    }

    [Fact]
    public async Task DeleteTrade_TheLastOne_LeavesHoldingEmpty()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();
        await user.TradeAsync(holding.Id, "Buy", 2, 1000);
        var trade = Assert.Single((await user.GetActivityAsync(holding.Id)).Trades);

        var updated = await (await user.Client.DeleteAsync($"{Base}/trades/{trade.Id}")).ReadData<InvestmentHoldingDto>();

        Assert.Equal(0m, updated.Quantity);
        Assert.Equal(0m, updated.AverageCostUsd);
        Assert.Equal(0m, updated.InvestedUsd);
    }

    [Fact]
    public async Task DeleteTrade_Twice_SecondReturns404()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();
        await user.TradeAsync(holding.Id, "Buy", 2, 1000);
        var trade = Assert.Single((await user.GetActivityAsync(holding.Id)).Trades);

        await user.Client.DeleteAsync($"{Base}/trades/{trade.Id}");
        var response = await user.Client.DeleteAsync($"{Base}/trades/{trade.Id}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetActivity_AllHoldings_ListsNewestFirst()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();
        var a = await user.CreateHoldingAsync(group.Id);
        var b = await user.CreateHoldingAsync(group.Id);
        await user.TradeAsync(a.Id, "Buy", 1, 1000, date: TodayAr.AddDays(-3));
        await user.TradeAsync(b.Id, "Buy", 1, 1000, date: TodayAr.AddDays(-1));
        await user.TradeAsync(a.Id, "Buy", 1, 1000, date: TodayAr.AddDays(-2));

        var all = await user.GetActivityAsync();
        var onlyA = await user.GetActivityAsync(a.Id);

        Assert.Equal([-1, -2, -3], all.Trades.Select(t => t.Date.DayNumber - TodayAr.DayNumber));
        Assert.Equal(2, onlyA.Trades.Count);
        Assert.All(onlyA.Trades, t => Assert.Equal(a.Id, t.HoldingId));
    }

    private async Task AddTradesDirectlyAsync(Guid userId, Guid holdingId, int count)
    {
        await using var db = api.CreateDbContext();
        var date = TodayAr.AddDays(-1);
        for (var i = 0; i < count; i++)
        {
            db.InvestmentTrades.Add(new InvestmentTrade
            {
                Id = Guid.NewGuid(), UserId = userId, HoldingId = holdingId, Date = date, Type = InvestmentTradeType.Buy,
                Quantity = 1, PriceArs = 1000, UsdRate = 1000, PriceUsd = 1, CreatedAt = DateTime.UtcNow,
            });
        }
        await db.SaveChangesAsync();
    }
}
