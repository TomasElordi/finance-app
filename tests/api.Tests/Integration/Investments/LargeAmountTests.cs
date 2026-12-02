using System.Net;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.Investments.InvestmentApi;

namespace api.Tests.Integration.Investments;

// Absurd prices, quantities and amounts. There's no upper limit today; whatever the API
// decides (accept or reject with 400), it must never answer 500, and the portfolio must
// stay readable afterwards: a value that breaks every later GET locks the user out of
// their own investments.
[Collection(ApiCollection.Name)]
public class LargeAmountTests(ApiFactory api)
{
    private const decimal Huge = 1e20m;
    private static readonly decimal Max = decimal.MaxValue;

    private static async Task AssertPortfolioStillReadableAsync(TestUser user)
    {
        var portfolio = await user.Client.GetAsync(Base);
        AssertNotServerError(portfolio, "GET portfolio");
        var history = await user.Client.GetAsync($"{Base}/history");
        AssertNotServerError(history, "GET history");
        var activity = await user.Client.GetAsync($"{Base}/activity");
        AssertNotServerError(activity, "GET activity");
    }

    [Fact(Skip = "BUG: no upper limit on trade quantity/price; quantity x PriceUsd overflows decimal in Recalculate (InvestmentService.cs:439) and the endpoint answers 500.")]
    public async Task AddTrade_HugeQuantityAndPrice_IsNotAServerError()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var response = await user.PostTradeAsync(holding.Id, "Buy", Huge, Huge, usdRate: 1);

        AssertNotServerError(response, "POST trade");
        await AssertPortfolioStillReadableAsync(user);
    }

    [Fact]
    public async Task AddTrade_MaxDecimalQuantity_IsNotAServerError()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync(priceArs: 1000);

        var response = await user.PostTradeAsync(holding.Id, "Buy", Max, 1000, usdRate: 1000);

        AssertNotServerError(response, "POST trade");
        await AssertPortfolioStillReadableAsync(user);
    }

    [Fact(Skip = "BUG: no upper limit on trade price; PriceArs / UsdRate overflows decimal in NewTrade (InvestmentService.cs:421) and the endpoint answers 500.")]
    public async Task AddTrade_TinyRate_IsNotAServerError()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var response = await user.PostTradeAsync(holding.Id, "Buy", 1, Max, usdRate: 0.0001m);

        AssertNotServerError(response, "POST trade");
        await AssertPortfolioStillReadableAsync(user);
    }

    [Fact(Skip = "BUG: no upper limit on the trade fee; FeeArs / UsdRate overflows decimal in NewTrade (InvestmentService.cs:423) and the endpoint answers 500.")]
    public async Task AddTrade_HugeFee_IsNotAServerError()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var response = await user.PostTradeAsync(holding.Id, "Buy", 1, 1000, usdRate: 0.5m, feeArs: Max);

        AssertNotServerError(response, "POST trade");
        await AssertPortfolioStillReadableAsync(user);
    }

    [Fact(Skip = "BUG: no upper limit on the holding price; PriceArs / rate overflows decimal in BuildPortfolio (InvestmentService.cs:650). The value is saved before the portfolio is built, so every later GET /api/investments also answers 500 and the user is locked out of their portfolio.")]
    public async Task CreateHolding_MaxDecimalPrice_IsNotAServerError()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(0.5m);
        var group = await user.CreateGroupAsync();

        var response = await user.PostHoldingAsync(group.Id, "MAXP", priceArs: Max);

        AssertNotServerError(response, "POST holding");
        await AssertPortfolioStillReadableAsync(user);
    }

    [Fact]
    public async Task UpdatePrices_MaxDecimalPriceOnAHeldPosition_IsNotAServerError()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync(usdRate: 1000);
        await user.TradeAsync(holding.Id, "Buy", 2, 1000);

        var response = await user.Client.PutJson($"{Base}/prices", new
        {
            usdRate = 1000,
            prices = new[] { new { holdingId = holding.Id, priceArs = Max } },
        });

        AssertNotServerError(response, "PUT prices");
        await AssertPortfolioStillReadableAsync(user);
    }

    [Fact(Skip = "BUG: no upper limit on bulk prices nor lower limit on the rate; PriceArs / rate overflows decimal in BuildPortfolio (InvestmentService.cs:650). The value is saved before the portfolio is built, so every later GET /api/investments also answers 500 and the user is locked out of their portfolio.")]
    public async Task UpdatePrices_HugePriceAndTinyRate_IsNotAServerError()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync(usdRate: 1000);
        await user.TradeAsync(holding.Id, "Buy", Huge, 1000);

        var response = await user.Client.PutJson($"{Base}/prices", new
        {
            usdRate = 1e-20m,
            prices = new[] { new { holdingId = holding.Id, priceArs = Huge } },
        });

        AssertNotServerError(response, "PUT prices");
        await AssertPortfolioStillReadableAsync(user);
    }

    [Fact(Skip = "BUG: no upper limit on targetAmountUsd; target x TargetPercent overflows decimal in BuildPortfolio (InvestmentService.cs:679). The value is saved before the portfolio is built, so every later GET /api/investments also answers 500 and the user is locked out of their portfolio.")]
    public async Task UpdatePortfolio_MaxDecimalTargetWithAHoldingAt100Percent_IsNotAServerError()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, targetPercent: 100);

        var response = await user.Client.PutJson($"{Base}/portfolio", new { targetAmountUsd = Max, usdRate = 1000 });

        AssertNotServerError(response, "PUT portfolio");
        await AssertPortfolioStillReadableAsync(user);
    }

    [Fact]
    public async Task UpdatePortfolio_MaxDecimalRate_IsNotAServerError()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();
        await user.TradeAsync(holding.Id, "Buy", 1, 1000);

        var response = await user.Client.PutJson($"{Base}/portfolio", new { targetAmountUsd = 0, usdRate = Max });

        AssertNotServerError(response, "PUT portfolio");
        await AssertPortfolioStillReadableAsync(user);
    }

    [Fact(Skip = "BUG: no upper limit on income amounts; the SQL SUM of AmountUsd in GetPortfolioAsync (InvestmentService.cs:27-31) exceeds decimal and can't be read back. The value is saved before the portfolio is built, so every later GET /api/investments also answers 500 and the user is locked out of their portfolio.")]
    public async Task AddIncome_MaxDecimalInUsdTwice_IsNotAServerError()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var first = await user.PostIncomeAsync(holding.Id, Max);
        var second = await user.PostIncomeAsync(holding.Id, Max);

        AssertNotServerError(first, "POST income");
        AssertNotServerError(second, "POST income");
        await AssertPortfolioStillReadableAsync(user);
    }

    [Fact(Skip = "BUG: no upper limit on income amounts; Amount / UsdRate overflows decimal in AddIncomeAsync (InvestmentService.cs:357) and the endpoint answers 500.")]
    public async Task AddIncome_MaxDecimalInArsAtATinyRate_IsNotAServerError()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var response = await user.PostIncomeAsync(holding.Id, Max, "ARS", usdRate: 0.5m);

        AssertNotServerError(response, "POST income");
        await AssertPortfolioStillReadableAsync(user);
    }

    [Fact]
    public async Task AddIncome_Huge_IsNotAServerError()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var response = await user.PostIncomeAsync(holding.Id, Huge);

        AssertNotServerError(response, "POST income");
        await AssertPortfolioStillReadableAsync(user);
    }

    [Fact]
    public async Task Simulate_AboveTheCap_Returns400()
    {
        var user = await api.CreateUserAsync();
        await user.CreateGroupAndHoldingAsync();

        var response = await user.Client.PostJson($"{Base}/simulate", new { amount = Huge, currency = "USD" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Simulate_MaxAmountInArsAtATinyRate_IsNotAServerError()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(0.0001m);
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, priceArs: 0.0001m, targetPercent: 100);

        var response = await user.Client.PostJson($"{Base}/simulate", new { amount = 1_000_000_000_000m, currency = "ARS" });

        AssertNotServerError(response, "POST simulate");
    }

    [Fact]
    public async Task AnyEndpoint_NumberBeyondDecimalRange_Returns400()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync();

        var content = new StringContent(
            $$"""{"holdingId":"{{holding.Id}}","type":"Buy","quantity":1e40,"priceArs":1,"usdRate":1}""",
            System.Text.Encoding.UTF8, "application/json");
        var response = await user.Client.PostAsync($"{Base}/trades", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
