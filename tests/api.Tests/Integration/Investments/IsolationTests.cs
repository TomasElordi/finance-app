using System.Net;
using api.DTOs;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.Investments.InvestmentApi;

namespace api.Tests.Integration.Investments;

// Every id in the investments API belongs to one user. Another user passing it must get
// 404 or 400 (never a success, never a 500), and the owner's data must stay as it was.
[Collection(ApiCollection.Name)]
public class IsolationTests(ApiFactory api)
{
    private sealed record Owned(TestUser Owner, Guid GroupId, Guid HoldingId, Guid TradeId, Guid IncomeId);

    private async Task<Owned> CreateOwnerAsync()
    {
        var owner = await api.CreateUserAsync("Owner");
        await owner.SetPortfolioAsync(1000, 5000);
        var group = await owner.CreateGroupAsync("Owner group");
        var holding = await owner.CreateHoldingAsync(group.Id, ticker: "OWNED", priceArs: 2000, targetPercent: 50);
        await owner.TradeAsync(holding.Id, "Buy", 3, 1000);
        Assert.Equal(HttpStatusCode.OK, (await owner.PostIncomeAsync(holding.Id, 5)).StatusCode);
        var activity = await owner.GetActivityAsync(holding.Id);
        return new Owned(owner, group.Id, holding.Id, activity.Trades.Single().Id, activity.Incomes.Single().Id);
    }

    private static void AssertRejected(HttpResponseMessage response)
    {
        Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest,
            $"Expected 404 or 400, got {(int)response.StatusCode}");
    }

    // The owner's portfolio after the intruder's attempts must be exactly as before.
    private static async Task AssertOwnerUntouchedAsync(Owned owned)
    {
        var portfolio = await owned.Owner.GetPortfolioAsync();
        var group = Assert.Single(portfolio.Groups);
        Assert.Equal("Owner group", group.Name);
        Assert.Equal("blue", group.Color);
        var holding = Assert.Single(group.Holdings);
        Assert.Equal("OWNED", holding.Ticker);
        Assert.Equal(2000m, holding.PriceArs);
        Assert.Equal(50m, holding.TargetPercent);
        Assert.Equal(3m, holding.Quantity);
        Assert.Equal(5m, holding.IncomeUsd);
        Assert.Equal(1000m, portfolio.UsdRate);
        var activity = await owned.Owner.GetActivityAsync();
        Assert.Single(activity.Trades);
        Assert.Single(activity.Incomes);
    }

    [Fact]
    public async Task GetPortfolio_OtherUser_SeesNothingOfTheOwner()
    {
        var owned = await CreateOwnerAsync();
        var intruder = await api.CreateUserAsync();

        var portfolio = await intruder.GetPortfolioAsync();
        var history = await (await intruder.Client.GetAsync($"{Base}/history")).ReadData<List<InvestmentSnapshotDto>>();
        var activity = await intruder.GetActivityAsync();

        Assert.Empty(portfolio.Groups);
        Assert.Equal(0, portfolio.UsdRate);
        Assert.Empty(history);
        Assert.Empty(activity.Trades);
        Assert.Empty(activity.Incomes);
        await AssertOwnerUntouchedAsync(owned);
    }

    // A filter, not a lookup: an empty result reveals nothing, so 200 is fine here.
    [Fact]
    public async Task GetActivity_OtherUsersHoldingId_ReturnsNothing()
    {
        var owned = await CreateOwnerAsync();
        var intruder = await api.CreateUserAsync();

        var response = await intruder.Client.GetAsync($"{Base}/activity?holdingId={owned.HoldingId}");

        AssertNotServerError(response, "GET activity");
        if (response.IsSuccessStatusCode)
        {
            var activity = await response.ReadData<InvestmentActivityDto>();
            Assert.Empty(activity.Trades);
            Assert.Empty(activity.Incomes);
        }
    }

    [Fact]
    public async Task Simulate_OtherUser_DoesNotUseTheOwnersHoldings()
    {
        await CreateOwnerAsync();
        var intruder = await api.CreateUserAsync();
        await intruder.SetPortfolioAsync(1000);

        var plan = await (await intruder.Client.PostJson($"{Base}/simulate", new { amount = 100, currency = "USD" }))
            .ReadData<ContributionPlanDto>();

        Assert.Empty(plan.Lines);
    }

    [Fact]
    public async Task UpdateGroup_OtherUsersGroup_IsRejected()
    {
        var owned = await CreateOwnerAsync();
        var intruder = await api.CreateUserAsync();

        var response = await intruder.Client.PutJson($"{Base}/groups/{owned.GroupId}", new { name = "Hacked", color = "red" });

        AssertRejected(response);
        await AssertOwnerUntouchedAsync(owned);
    }

    [Fact]
    public async Task DeleteGroup_OtherUsersGroup_IsRejected()
    {
        var owner = await api.CreateUserAsync();
        var emptyGroup = await owner.CreateGroupAsync("Empty");
        var intruder = await api.CreateUserAsync();

        var response = await intruder.Client.DeleteAsync($"{Base}/groups/{emptyGroup.Id}");

        AssertRejected(response);
        Assert.Single((await owner.GetPortfolioAsync()).Groups);
    }

    [Fact]
    public async Task CreateHolding_InOtherUsersGroup_IsRejected()
    {
        var owned = await CreateOwnerAsync();
        var intruder = await api.CreateUserAsync();

        var response = await intruder.PostHoldingAsync(owned.GroupId, "INTRUDE");

        AssertRejected(response);
        await AssertOwnerUntouchedAsync(owned);
        Assert.Empty((await intruder.GetPortfolioAsync()).Groups);
    }

    [Fact]
    public async Task UpdateHolding_OtherUsersHolding_IsRejected()
    {
        var owned = await CreateOwnerAsync();
        var intruder = await api.CreateUserAsync();
        var intruderGroup = await intruder.CreateGroupAsync();

        var response = await intruder.Client.PutJson($"{Base}/holdings/{owned.HoldingId}",
            new { groupId = intruderGroup.Id, ticker = "STOLEN", priceArs = 1, targetPercent = 1 });

        AssertRejected(response);
        await AssertOwnerUntouchedAsync(owned);
    }

    [Fact]
    public async Task UpdateHolding_MoveOwnHoldingIntoOtherUsersGroup_IsRejected()
    {
        var owned = await CreateOwnerAsync();
        var intruder = await api.CreateUserAsync();
        var (_, own) = await intruder.CreateGroupAndHoldingAsync();

        var response = await intruder.Client.PutJson($"{Base}/holdings/{own.Id}",
            new { groupId = owned.GroupId, ticker = own.Ticker, priceArs = 1, targetPercent = 1 });

        AssertRejected(response);
        await AssertOwnerUntouchedAsync(owned);
    }

    [Fact]
    public async Task DeleteHolding_OtherUsersHolding_IsRejected()
    {
        var owned = await CreateOwnerAsync();
        var intruder = await api.CreateUserAsync();

        var response = await intruder.Client.DeleteAsync($"{Base}/holdings/{owned.HoldingId}");

        AssertRejected(response);
        await AssertOwnerUntouchedAsync(owned);
    }

    [Theory]
    [InlineData("Buy")]
    [InlineData("Sell")]
    public async Task AddTrade_OnOtherUsersHolding_IsRejected(string type)
    {
        var owned = await CreateOwnerAsync();
        var intruder = await api.CreateUserAsync();

        var response = await intruder.PostTradeAsync(owned.HoldingId, type, 1, 1000);

        AssertRejected(response);
        await AssertOwnerUntouchedAsync(owned);
    }

    [Fact]
    public async Task DeleteTrade_OtherUsersTrade_IsRejected()
    {
        var owned = await CreateOwnerAsync();
        var intruder = await api.CreateUserAsync();

        var response = await intruder.Client.DeleteAsync($"{Base}/trades/{owned.TradeId}");

        AssertRejected(response);
        await AssertOwnerUntouchedAsync(owned);
    }

    [Fact]
    public async Task AddIncome_OnOtherUsersHolding_IsRejected()
    {
        var owned = await CreateOwnerAsync();
        var intruder = await api.CreateUserAsync();

        var response = await intruder.PostIncomeAsync(owned.HoldingId, 1000);

        AssertRejected(response);
        await AssertOwnerUntouchedAsync(owned);
    }

    [Fact]
    public async Task DeleteIncome_OtherUsersIncome_IsRejected()
    {
        var owned = await CreateOwnerAsync();
        var intruder = await api.CreateUserAsync();

        var response = await intruder.Client.DeleteAsync($"{Base}/incomes/{owned.IncomeId}");

        AssertRejected(response);
        await AssertOwnerUntouchedAsync(owned);
    }

    [Fact]
    public async Task UpdatePrices_OtherUsersHolding_IsRejected()
    {
        var owned = await CreateOwnerAsync();
        var intruder = await api.CreateUserAsync();

        var response = await intruder.Client.PutJson($"{Base}/prices", new
        {
            usdRate = 1,
            prices = new[] { new { holdingId = owned.HoldingId, priceArs = 0.01m } },
        });

        AssertRejected(response);
        await AssertOwnerUntouchedAsync(owned);
        Assert.Equal(0, (await intruder.GetPortfolioAsync()).UsdRate);
    }

    [Fact]
    public async Task UpdatePrices_OwnAndOtherUsersHoldingMixed_IsRejectedAndChangesNeither()
    {
        var owned = await CreateOwnerAsync();
        var intruder = await api.CreateUserAsync();
        var (_, own) = await intruder.CreateGroupAndHoldingAsync(priceArs: 1000);

        var response = await intruder.Client.PutJson($"{Base}/prices", new
        {
            usdRate = 1000,
            prices = new[] { new { holdingId = own.Id, priceArs = 5m }, new { holdingId = owned.HoldingId, priceArs = 5m } },
        });

        AssertRejected(response);
        await AssertOwnerUntouchedAsync(owned);
        Assert.Equal(1000m, (await intruder.GetPortfolioAsync()).Groups.Single().Holdings.Single().PriceArs);
    }

    [Fact]
    public async Task UpdatePortfolio_ChangesOnlyTheCallersPortfolio()
    {
        var owned = await CreateOwnerAsync();
        var intruder = await api.CreateUserAsync();

        await intruder.SetPortfolioAsync(1, 1);

        await AssertOwnerUntouchedAsync(owned);
        Assert.Equal(5000m, (await owned.Owner.GetPortfolioAsync()).TargetAmountUsd);
    }

    [Fact]
    public async Task DeleteTrade_OwnersIdsSwapped_DoNotCrossBetweenEndpoints()
    {
        // A holding id where a trade id is expected (and vice versa) must not match anything.
        var owned = await CreateOwnerAsync();

        var asTrade = await owned.Owner.Client.DeleteAsync($"{Base}/trades/{owned.HoldingId}");
        var asIncome = await owned.Owner.Client.DeleteAsync($"{Base}/incomes/{owned.TradeId}");
        var asHolding = await owned.Owner.Client.DeleteAsync($"{Base}/holdings/{owned.IncomeId}");

        Assert.Equal(HttpStatusCode.NotFound, asTrade.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, asIncome.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, asHolding.StatusCode);
        await AssertOwnerUntouchedAsync(owned);
    }
}
