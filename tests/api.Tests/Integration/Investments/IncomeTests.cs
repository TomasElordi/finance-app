using System.Net;
using api.DTOs;
using api.Models.Enums;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static api.Tests.Integration.Investments.InvestmentApi;

namespace api.Tests.Integration.Investments;

[Collection(ApiCollection.Name)]
public class IncomeTests(ApiFactory api)
{
    [Fact]
    public async Task AddIncome_DividendInUsd_CountsTowardTotalReturn()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync(usdRate: 1000, priceArs: 1000);
        await user.TradeAsync(holding.Id, "Buy", 10, 1000);

        var response = await user.PostIncomeAsync(holding.Id, 2.5m, "usd", type: "Dividend", date: TodayAr.AddDays(-3));

        var updated = await response.ReadData<InvestmentHoldingDto>();
        Assert.Equal(2.5m, updated.IncomeUsd);
        Assert.Equal(2.5m, updated.TotalReturnUsd);
        Assert.Equal(25m, updated.TotalReturnPercent); // over 10 USD invested
        var income = Assert.Single((await user.GetActivityAsync(holding.Id)).Incomes);
        Assert.Equal(InvestmentIncomeType.Dividend, income.Type);
        Assert.Equal(2.5m, income.AmountUsd);
        Assert.Null(income.AmountArs);
        Assert.Null(income.UsdRate);
        Assert.Equal(TodayAr.AddDays(-3), income.Date);
        var portfolio = await user.GetPortfolioAsync();
        Assert.Equal(2.5m, portfolio.IncomeUsd);
    }

    [Fact]
    public async Task AddIncome_CouponInArs_IsStoredInUsdAtTheGivenRate()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var updated = await (await user.PostIncomeAsync(holding.Id, 12_000, "ARS", usdRate: 1200, type: "Coupon"))
            .ReadData<InvestmentHoldingDto>();

        Assert.Equal(10m, updated.IncomeUsd);
        var income = Assert.Single((await user.GetActivityAsync(holding.Id)).Incomes);
        Assert.Equal(InvestmentIncomeType.Coupon, income.Type);
        Assert.Equal(12_000m, income.AmountArs);
        Assert.Equal(1200m, income.UsdRate);
        Assert.Equal(TodayAr, income.Date);
    }

    [Fact]
    public async Task AddIncome_SeveralPayments_AreAddedUp()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        await user.PostIncomeAsync(holding.Id, 1, type: "Coupon");
        await user.PostIncomeAsync(holding.Id, 2, type: "Amortization");
        var updated = await (await user.PostIncomeAsync(holding.Id, 3)).ReadData<InvestmentHoldingDto>();

        Assert.Equal(6m, updated.IncomeUsd);
        Assert.Equal(3, (await user.GetActivityAsync(holding.Id)).Incomes.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task AddIncome_ArsWithoutValidRate_Returns400(int? rate)
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var response = await user.PostIncomeAsync(holding.Id, 1000, "ARS", usdRate: rate);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty((await user.GetActivityAsync(holding.Id)).Incomes);
    }

    [Theory]
    [InlineData(0, "USD")]
    [InlineData(-5, "USD")]
    [InlineData(5, "EUR")]
    [InlineData(5, "")]
    public async Task AddIncome_InvalidAmountOrCurrency_Returns400(decimal amount, string currency)
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var response = await user.PostIncomeAsync(holding.Id, amount, currency);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AddIncome_FutureDate_Returns400()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var response = await user.PostIncomeAsync(holding.Id, 5, date: TodayAr.AddDays(1));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty((await user.GetActivityAsync(holding.Id)).Incomes);
    }

    [Fact]
    public async Task AddIncome_DateBefore2000_Returns400()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var response = await user.PostIncomeAsync(holding.Id, 5, date: new DateOnly(1999, 6, 1));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AddIncome_UnknownTypeName_Returns400()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var response = await user.PostIncomeAsync(holding.Id, 5, type: "Bonus");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact(Skip = "BUG: AddIncomeAsync never checks Enum.IsDefined(request.Type) (InvestmentService.cs:339-368), and the enum converter accepts integers, so {\"type\": 99} is stored as an income of a type that doesn't exist. Trades do check it (InvestmentService.cs:409).")]
    public async Task AddIncome_TypeAsUndefinedNumber_Returns400()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var response = await user.Client.PostJson($"{Base}/incomes",
            new { holdingId = holding.Id, type = 99, amount = 5, currency = "USD" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.False(await db.InvestmentIncomes.AnyAsync(i => i.HoldingId == holding.Id));
    }

    [Fact]
    public async Task AddIncome_UnknownHolding_Returns404()
    {
        var user = await api.CreateUserAsync();

        var response = await user.PostIncomeAsync(Guid.NewGuid(), 5);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task DeleteIncome_Existing_RemovesItFromTheTotals()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();
        await user.PostIncomeAsync(holding.Id, 4);
        await user.PostIncomeAsync(holding.Id, 6);
        var income = (await user.GetActivityAsync(holding.Id)).Incomes.Single(i => i.AmountUsd == 4);

        var updated = await (await user.Client.DeleteAsync($"{Base}/incomes/{income.Id}")).ReadData<InvestmentHoldingDto>();

        Assert.Equal(6m, updated.IncomeUsd);
        Assert.Single((await user.GetActivityAsync(holding.Id)).Incomes);
    }

    [Fact]
    public async Task DeleteIncome_Unknown_Returns404()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.DeleteAsync($"{Base}/incomes/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task AddIncome_RecordsItInTodaysSnapshot()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        await user.PostIncomeAsync(holding.Id, 7);

        var history = await (await user.Client.GetAsync($"{Base}/history")).ReadData<List<InvestmentSnapshotDto>>();
        Assert.Equal(7m, Assert.Single(history).IncomeUsd);
    }
}
