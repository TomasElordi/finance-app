using System.Net;
using api.DTOs;
using api.Models;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static api.Tests.Integration.Investments.InvestmentApi;

namespace api.Tests.Integration.Investments;

[Collection(ApiCollection.Name)]
public class PortfolioTests(ApiFactory api)
{
    [Fact]
    public async Task GetPortfolio_NewUser_ReturnsEmptyPortfolio()
    {
        var user = await api.CreateUserAsync();

        var portfolio = await user.GetPortfolioAsync();

        Assert.Equal(0, portfolio.UsdRate);
        Assert.Equal(0, portfolio.TargetAmountUsd);
        Assert.Null(portfolio.UpdatedAt);
        Assert.Empty(portfolio.Groups);
        Assert.Equal(0, portfolio.ValueUsd);
    }

    [Fact]
    public async Task GetPortfolio_WithoutToken_Returns401()
    {
        var response = await api.CreateClient().GetAsync(Base);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task UpdatePortfolio_ValidValues_StoresRateAndTarget()
    {
        var user = await api.CreateUserAsync();

        var portfolio = await user.SetPortfolioAsync(1250.5m, 10_000);

        Assert.Equal(1250.5m, portfolio.UsdRate);
        Assert.Equal(10_000, portfolio.TargetAmountUsd);
        var again = await user.GetPortfolioAsync();
        Assert.Equal(1250.5m, again.UsdRate);
        Assert.NotNull(again.UpdatedAt);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task UpdatePortfolio_RateNotPositive_Returns400(decimal rate)
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.PutJson($"{Base}/portfolio", new { targetAmountUsd = 100, usdRate = rate });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, (await user.GetPortfolioAsync()).UsdRate);
    }

    [Fact]
    public async Task UpdatePortfolio_NegativeTarget_Returns400()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.PutJson($"{Base}/portfolio", new { targetAmountUsd = -1, usdRate = 1000 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UpdatePortfolio_MissingBody_Returns400()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.PutJson($"{Base}/portfolio", new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetPortfolio_ValuesHoldingsInUsdAtThePortfolioRate()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000, targetAmountUsd: 5000);
        var group = await user.CreateGroupAsync();
        var holding = await user.CreateHoldingAsync(group.Id, priceArs: 20_000, targetPercent: 40);
        await user.TradeAsync(holding.Id, "Buy", 10, priceArs: 10_000, usdRate: 1000);

        var portfolio = await user.GetPortfolioAsync();

        var h = portfolio.Groups.Single().Holdings.Single();
        Assert.Equal(20m, h.PriceUsd);
        Assert.Equal(200m, h.ValueUsd);
        Assert.Equal(100m, h.CostUsd);
        Assert.Equal(100m, h.GainUsd);
        Assert.Equal(100m, h.GainPercent);
        Assert.Equal(2000m, h.TargetAmountUsd);
        Assert.Equal(100m, h.ActualPercent);
        Assert.Equal(200m, portfolio.ValueUsd);
        Assert.Equal(40m, portfolio.TargetPercent);
    }

    [Fact]
    public async Task UpdatePortfolio_NewRate_RevaluesTheHoldings()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync(usdRate: 1000, priceArs: 10_000);
        await user.TradeAsync(holding.Id, "Buy", 1, 10_000);

        var portfolio = await user.SetPortfolioAsync(2000);

        Assert.Equal(5m, portfolio.ValueUsd);
    }

    // ---- Bulk price update ----

    [Fact]
    public async Task UpdatePrices_SeveralHoldings_UpdatesPricesAndRate()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();
        var a = await user.CreateHoldingAsync(group.Id, priceArs: 100);
        var b = await user.CreateHoldingAsync(group.Id, priceArs: 200);
        var untouched = await user.CreateHoldingAsync(group.Id, priceArs: 300);

        var response = await user.Client.PutJson($"{Base}/prices", new
        {
            usdRate = 1100,
            prices = new[] { new { holdingId = a.Id, priceArs = 150m }, new { holdingId = b.Id, priceArs = 250m } },
        });

        var portfolio = await response.ReadData<InvestmentPortfolioDto>();
        var holdings = portfolio.Groups.Single().Holdings.ToDictionary(h => h.Id);
        Assert.Equal(1100m, portfolio.UsdRate);
        Assert.Equal(150m, holdings[a.Id].PriceArs);
        Assert.Equal(250m, holdings[b.Id].PriceArs);
        Assert.Equal(300m, holdings[untouched.Id].PriceArs);
        // The first update keeps the replaced price as the previous one, valued at the old rate.
        Assert.Equal(100m, holdings[a.Id].PreviousPriceArs);
        Assert.Equal(0.1m, holdings[a.Id].PreviousPriceUsd);
    }

    [Fact]
    public async Task UpdatePrices_EmptyList_OnlyChangesTheRate()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);

        var response = await user.Client.PutJson($"{Base}/prices", new { usdRate = 1300, prices = Array.Empty<object>() });

        Assert.Equal(1300m, (await response.ReadData<InvestmentPortfolioDto>()).UsdRate);
    }

    [Fact]
    public async Task UpdatePrices_DuplicateHolding_Returns400AndChangesNothing()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync(priceArs: 100);

        var response = await user.Client.PutJson($"{Base}/prices", new
        {
            usdRate = 1000,
            prices = new[] { new { holdingId = holding.Id, priceArs = 1m }, new { holdingId = holding.Id, priceArs = 2m } },
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(100m, (await user.GetPortfolioAsync()).Groups.Single().Holdings.Single().PriceArs);
    }

    [Fact]
    public async Task UpdatePrices_NegativePrice_Returns400()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync(priceArs: 100);

        var response = await user.Client.PutJson($"{Base}/prices", new
        {
            usdRate = 1000,
            prices = new[] { new { holdingId = holding.Id, priceArs = -0.01m } },
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(100m, (await user.GetPortfolioAsync()).Groups.Single().Holdings.Single().PriceArs);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task UpdatePrices_RateNotPositive_Returns400(decimal rate)
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var response = await user.Client.PutJson($"{Base}/prices", new
        {
            usdRate = rate,
            prices = new[] { new { holdingId = holding.Id, priceArs = 5m } },
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UpdatePrices_UnknownHolding_Returns404AndChangesNothing()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync(priceArs: 100);

        var response = await user.Client.PutJson($"{Base}/prices", new
        {
            usdRate = 1000,
            prices = new[] { new { holdingId = holding.Id, priceArs = 5m }, new { holdingId = Guid.NewGuid(), priceArs = 5m } },
        });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(100m, (await user.GetPortfolioAsync()).Groups.Single().Holdings.Single().PriceArs);
    }

    [Fact]
    public async Task UpdatePrices_MoreThan200_Returns400()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);

        var prices = Enumerable.Range(0, 201).Select(_ => new { holdingId = Guid.NewGuid(), priceArs = 1m }).ToArray();
        var response = await user.Client.PutJson($"{Base}/prices", new { usdRate = 1000, prices });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UpdatePrices_TwiceTheSameDay_KeepsThePreviousPriceOfTheFirstUpdate()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync(priceArs: 100);

        await user.Client.PutJson($"{Base}/prices", new { usdRate = 1000, prices = new[] { new { holdingId = holding.Id, priceArs = 110m } } });
        var response = await user.Client.PutJson($"{Base}/prices", new { usdRate = 1000, prices = new[] { new { holdingId = holding.Id, priceArs = 120m } } });

        var h = (await response.ReadData<InvestmentPortfolioDto>()).Groups.Single().Holdings.Single();
        Assert.Equal(120m, h.PriceArs);
        Assert.Equal(100m, h.PreviousPriceArs);
        Assert.Equal(20m, h.PriceChangePercentArs);
    }

    // ---- Snapshots and history ----

    [Fact]
    public async Task GetHistory_NoRateYet_RecordsNoSnapshot()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id);

        var history = await (await user.Client.GetAsync($"{Base}/history")).ReadData<List<InvestmentSnapshotDto>>();

        Assert.Empty(history);
    }

    [Fact]
    public async Task GetHistory_SeveralChangesTheSameDay_KeepsOneSnapshotWithTheLatestValues()
    {
        var user = await api.CreateUserAsync();
        var (group, holding) = await user.CreateGroupAndHoldingAsync(usdRate: 1000, priceArs: 2000);
        await user.TradeAsync(holding.Id, "Buy", 5, 1000);
        await user.SetPortfolioAsync(500);

        var history = await (await user.Client.GetAsync($"{Base}/history")).ReadData<List<InvestmentSnapshotDto>>();

        var snapshot = Assert.Single(history);
        Assert.Equal(TodayAr, snapshot.Date);
        Assert.Equal(500m, snapshot.UsdRate);
        Assert.Equal(20m, snapshot.ValueUsd); // 5 × 2000 / 500
        Assert.Equal(5m, snapshot.CostUsd);   // 5 × 1000 / 1000
        Assert.Equal(5m, snapshot.InvestedUsd);
        var g = Assert.Single(snapshot.Groups);
        Assert.Equal(group.Name, g.Name);
        Assert.Equal(20m, g.ValueUsd);
    }

    [Fact]
    public async Task GetHistory_Months_FiltersOlderSnapshots()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000); // today's snapshot
        await using (var db = api.CreateDbContext())
        {
            foreach (var daysAgo in new[] { 20, 80, 400, 3000 })
            {
                db.InvestmentSnapshots.Add(new InvestmentSnapshot
                {
                    Id = Guid.NewGuid(), UserId = user.Id, Date = TodayAr.AddDays(-daysAgo),
                    UsdRate = 900, ValueUsd = daysAgo, CostUsd = 0,
                });
            }
            await db.SaveChangesAsync();
        }

        async Task<List<InvestmentSnapshotDto>> History(string query) =>
            await (await user.Client.GetAsync($"{Base}/history{query}")).ReadData<List<InvestmentSnapshotDto>>();

        Assert.Equal(5, (await History("")).Count);
        Assert.Equal(5, (await History("?months=0")).Count);
        Assert.Equal(5, (await History("?months=-3")).Count);
        Assert.Equal(2, (await History("?months=1")).Count);
        Assert.Equal(3, (await History("?months=6")).Count);
        Assert.Equal(4, (await History("?months=24")).Count);
        Assert.Equal(5, (await History($"?months={int.MaxValue}")).Count);
        var all = await History("");
        Assert.Equal(all.OrderBy(s => s.Date).Select(s => s.Date), all.Select(s => s.Date));
    }

    [Fact]
    public async Task GetHistory_InvalidMonths_Returns400()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.GetAsync($"{Base}/history?months=abc");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetHistory_DeletedGroup_StaysInOlderSnapshots()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync("Oro");
        await using (var db = api.CreateDbContext())
        {
            var yesterday = await db.InvestmentSnapshots.SingleAsync(s => s.UserId == user.Id);
            yesterday.Date = TodayAr.AddDays(-1);
            await db.SaveChangesAsync();
        }

        var delete = await user.Client.DeleteAsync($"{Base}/groups/{group.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);

        var history = await (await user.Client.GetAsync($"{Base}/history")).ReadData<List<InvestmentSnapshotDto>>();
        Assert.Equal(2, history.Count);
        Assert.Equal("Oro", Assert.Single(history[0].Groups).Name);
        Assert.Empty(history[1].Groups);
    }

    // ---- Contribution simulation ----

    [Fact]
    public async Task Simulate_SplitsTheContributionByTargetAndSavesNothing()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();
        var a = await user.CreateHoldingAsync(group.Id, ticker: "AAA", priceArs: 10_000, targetPercent: 60);
        var b = await user.CreateHoldingAsync(group.Id, ticker: "BBB", priceArs: 20_000, targetPercent: 40);
        var before = await user.GetPortfolioAsync();

        var response = await user.Client.PostJson($"{Base}/simulate", new { amount = 100, currency = "USD" });

        var plan = await response.ReadData<ContributionPlanDto>();
        Assert.Equal(100m, plan.AmountUsd);
        var lines = plan.Lines.ToDictionary(l => l.HoldingId);
        Assert.Equal(6m, lines[a.Id].Units);  // 60 USD at 10 USD each
        Assert.Equal(2m, lines[b.Id].Units);  // 40 USD at 20 USD each
        Assert.Equal(100m, plan.InvestedUsd);
        Assert.Equal(0m, plan.LeftoverUsd);
        var after = await user.GetPortfolioAsync();
        Assert.Equal(before.ValueUsd, after.ValueUsd);
        Assert.All(after.Groups.SelectMany(g => g.Holdings), h => Assert.Equal(0, h.Quantity));
        Assert.Empty((await user.GetActivityAsync()).Trades);
    }

    [Fact]
    public async Task Simulate_ArsAmount_IsConvertedAtThePortfolioRate()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, priceArs: 1000, targetPercent: 100);

        var plan = await (await user.Client.PostJson($"{Base}/simulate", new { amount = 50_000, currency = "ars" }))
            .ReadData<ContributionPlanDto>();

        Assert.Equal(50m, plan.AmountUsd);
        Assert.Equal(50m, Assert.Single(plan.Lines).Units);
    }

    [Fact]
    public async Task Simulate_WithoutRate_Returns400()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.PostJson($"{Base}/simulate", new { amount = 100, currency = "USD" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(0, "USD")]
    [InlineData(-10, "USD")]
    [InlineData(100, "EUR")]
    [InlineData(100, "")]
    [InlineData(1_000_000_000_001, "USD")]
    public async Task Simulate_InvalidAmountOrCurrency_Returns400(decimal amount, string currency)
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);

        var response = await user.Client.PostJson($"{Base}/simulate", new { amount, currency });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Simulate_NoHoldingWithTarget_LeavesEverythingUnassigned()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, targetPercent: 0);

        var plan = await (await user.Client.PostJson($"{Base}/simulate", new { amount = 100, currency = "USD" }))
            .ReadData<ContributionPlanDto>();

        Assert.Empty(plan.Lines);
        Assert.Equal(100m, plan.LeftoverUsd);
    }
}
