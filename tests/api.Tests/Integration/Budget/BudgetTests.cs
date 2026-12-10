using System.Net;
using api.DTOs;
using api.Models.Enums;
using api.Tests.Integration.Accounting;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static api.Tests.Integration.Accounting.AccountingApi;

namespace api.Tests.Integration.Budget;

[Collection(ApiCollection.Name)]
public class BudgetTests(ApiFactory api)
{
    internal static object Item(Guid accountId, int year, int month, decimal amount) => new { accountId, year, month, amount };

    internal static Task<HttpResponseMessage> UpsertAsync(TestUser user, params object[] items) =>
        user.Client.PostJson("/api/budget/bulk", items);

    internal static async Task<List<BudgetResponseDto>> GetBudgetsAsync(TestUser user, int year, int month) =>
        await (await user.Client.GetAsync($"/api/budget?year={year}&month={month}")).ReadData<List<BudgetResponseDto>>();

    private static async Task<List<BudgetSummaryItemDto>> GetSummaryAsync(TestUser user, int year, int month) =>
        await (await user.Client.GetAsync($"/api/budget/summary?year={year}&month={month}")).ReadData<List<BudgetSummaryItemDto>>();

    private static async Task<BudgetOverviewDto> GetOverviewAsync(TestUser user, int year, int month) =>
        await (await user.Client.GetAsync($"/api/budget/overview?year={year}&month={month}")).ReadData<BudgetOverviewDto>();

    // ---- Get / upsert ----

    [Fact]
    public async Task Get_NoBudgets_ReturnsEmptyList()
    {
        var user = await api.CreateUserAsync();

        Assert.Empty(await GetBudgetsAsync(user, 2026, 3));
    }

    [Fact]
    public async Task Upsert_NewItems_CreatesThemWithAccountNames()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await UpsertAsync(user, Item(chart.Groceries.Id, 2026, 3, 500), Item(chart.Transport.Id, 2026, 3, 120.50m));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.ReadData<List<BudgetResponseDto>>();
        Assert.Equal(2, result.Count);
        var budgets = await GetBudgetsAsync(user, 2026, 3);
        Assert.Equal(2, budgets.Count);
        var groceries = budgets.Single(b => b.GroupId == chart.Groceries.GroupId);
        Assert.Equal("Supermercado", groceries.GroupName);
        Assert.Equal(500m, groceries.Amount);
        Assert.Equal(2026, groceries.Year);
        Assert.Equal(3, groceries.Month);
        Assert.Equal(120.50m, budgets.Single(b => b.GroupId == chart.Transport.GroupId).Amount);
    }

    [Fact]
    public async Task Upsert_SameAccountAndPeriod_UpdatesTheExistingRow()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var first = (await (await UpsertAsync(user, Item(chart.Groceries.Id, 2026, 3, 500))).ReadData<List<BudgetResponseDto>>()).Single();

        var second = (await (await UpsertAsync(user, Item(chart.Groceries.Id, 2026, 3, 800))).ReadData<List<BudgetResponseDto>>()).Single();

        Assert.Equal(first.Id, second.Id);
        var budget = Assert.Single(await GetBudgetsAsync(user, 2026, 3));
        Assert.Equal(800m, budget.Amount);
        await using var db = api.CreateDbContext();
        Assert.Equal(1, await db.Budgets.CountAsync(b => b.UserId == user.Id));
    }

    [Fact]
    public async Task Upsert_OnlyTouchesTheGivenAccounts()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await UpsertAsync(user, Item(chart.Groceries.Id, 2026, 3, 500), Item(chart.Transport.Id, 2026, 3, 100));

        await UpsertAsync(user, Item(chart.Groceries.Id, 2026, 3, 600));

        var budgets = await GetBudgetsAsync(user, 2026, 3);
        Assert.Equal(600m, budgets.Single(b => b.GroupId == chart.Groceries.GroupId).Amount);
        Assert.Equal(100m, budgets.Single(b => b.GroupId == chart.Transport.GroupId).Amount);
    }

    [Fact]
    public async Task Upsert_SameAccountDifferentPeriods_KeepsOneRowPerPeriod()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        await UpsertAsync(user, Item(chart.Groceries.Id, 2026, 3, 500), Item(chart.Groceries.Id, 2026, 4, 550), Item(chart.Groceries.Id, 2027, 3, 600));

        Assert.Equal(500m, Assert.Single(await GetBudgetsAsync(user, 2026, 3)).Amount);
        Assert.Equal(550m, Assert.Single(await GetBudgetsAsync(user, 2026, 4)).Amount);
        Assert.Equal(600m, Assert.Single(await GetBudgetsAsync(user, 2027, 3)).Amount);
        Assert.Empty(await GetBudgetsAsync(user, 2026, 5));
    }

    [Fact]
    public async Task Upsert_ZeroAmount_IsAccepted()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await UpsertAsync(user, Item(chart.Groceries.Id, 2026, 3, 0));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0m, Assert.Single(await GetBudgetsAsync(user, 2026, 3)).Amount);
    }

    [Theory]
    [InlineData(2000, 1)]
    [InlineData(2100, 12)]
    public async Task Upsert_PeriodBoundaries_AreAccepted(int year, int month)
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await UpsertAsync(user, Item(chart.Groceries.Id, year, month, 10));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData(2026, 0)]
    [InlineData(2026, 13)]
    [InlineData(2026, -1)]
    [InlineData(1999, 6)]
    [InlineData(2101, 6)]
    public async Task Upsert_InvalidPeriod_Returns400AndStoresNothing(int year, int month)
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await UpsertAsync(user, Item(chart.Groceries.Id, 2026, 3, 10), Item(chart.Transport.Id, year, month, 10));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await GetBudgetsAsync(user, 2026, 3));
    }

    [Fact]
    public async Task Upsert_NegativeAmount_Returns400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await UpsertAsync(user, Item(chart.Groceries.Id, 2026, 3, -1));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await GetBudgetsAsync(user, 2026, 3));
    }

    [Fact]
    public async Task Upsert_EmptyList_Returns400()
    {
        var user = await api.CreateUserAsync();

        var response = await UpsertAsync(user);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Upsert_MoreThan500Items_Returns400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var items = Enumerable.Range(0, 501).Select(i => Item(chart.Groceries.Id, 2000 + i / 12, 1 + i % 12, 1)).ToArray();

        var response = await UpsertAsync(user, items);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(NatureType.Asset)]
    [InlineData(NatureType.Liability)]
    [InlineData(NatureType.Equity)]
    [InlineData(NatureType.Income)]
    public async Task Upsert_NonExpenseAccount_Returns400(NatureType nature)
    {
        var user = await api.CreateUserAsync();
        var account = await user.CreateAccountAsync("No gasto", nature);

        var response = await UpsertAsync(user, Item(account.Id, 2026, 3, 10));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Upsert_UnknownAccount_Returns400AndStoresNothing()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await UpsertAsync(user, Item(chart.Groceries.Id, 2026, 3, 10), Item(Guid.NewGuid(), 2026, 3, 10));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await GetBudgetsAsync(user, 2026, 3));
    }

    [Fact]
    public async Task Upsert_MissingFields_Returns400()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.PostJson("/api/budget/bulk", new[] { new { amount = 10m } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Upsert_SameAccountTwiceInOnePeriod_Returns400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await UpsertAsync(user, Item(chart.Groceries.Id, 2026, 3, 100), Item(chart.Groceries.Id, 2026, 3, 200));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await GetBudgetsAsync(user, 2026, 3));
    }

    [Fact]
    public async Task Upsert_SameAccountTwiceInOnePeriod_NeverCreatesTwoRows()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await UpsertAsync(user, Item(chart.Groceries.Id, 2026, 3, 100), Item(chart.Groceries.Id, 2026, 3, 200));

        Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.True((await GetBudgetsAsync(user, 2026, 3)).Count <= 1);
    }

    [Fact]
    public async Task Get_InvalidPeriod_Returns400()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.GetAsync("/api/budget?year=2026&month=13");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---- Delete ----

    [Fact]
    public async Task Delete_OwnBudget_Returns204AndRemovesIt()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var budget = (await (await UpsertAsync(user, Item(chart.Groceries.Id, 2026, 3, 500))).ReadData<List<BudgetResponseDto>>()).Single();

        var response = await user.Client.DeleteAsync($"/api/budget/{budget.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await GetBudgetsAsync(user, 2026, 3));
    }

    [Fact]
    public async Task Delete_UnknownBudget_Returns404()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.DeleteAsync($"/api/budget/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---- Summary / overview ----

    [Fact]
    public async Task Summary_ComputesActualAndPercentagePerBudgetedAccount()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await UpsertAsync(user, Item(chart.Groceries.Id, 2026, 3, 300), Item(chart.Transport.Id, 2026, 3, 300));
        await user.CreateEntryAsync(Utc(2026, 3, 2), Dr(chart.Groceries.Id, 100), Cr(chart.Cash.Id, 100));
        await user.CreateEntryAsync(Utc(2026, 3, 20), Dr(chart.Groceries.Id, 50.50m), Cr(chart.Card.Id, 50.50m));
        // Outside the period: not counted.
        await user.CreateEntryAsync(Utc(2026, 2, 28), Dr(chart.Groceries.Id, 999), Cr(chart.Cash.Id, 999));
        await user.CreateEntryAsync(Utc(2026, 4, 1), Dr(chart.Groceries.Id, 999), Cr(chart.Cash.Id, 999));

        var summary = await GetSummaryAsync(user, 2026, 3);

        Assert.Equal(2, summary.Count);
        var groceries = summary.Single(s => s.GroupId == chart.Groceries.GroupId);
        Assert.Equal("Supermercado", groceries.GroupName);
        Assert.Equal(300m, groceries.BudgetedAmount);
        Assert.Equal(150.50m, groceries.ActualAmount);
        Assert.Equal(50.17m, groceries.Percentage);
        var transport = summary.Single(s => s.GroupId == chart.Transport.GroupId);
        Assert.Equal(0m, transport.ActualAmount);
        Assert.Equal(0m, transport.Percentage);
    }

    [Fact]
    public async Task Summary_PeriodBoundsAreFirstToLastDayInUtc()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await UpsertAsync(user, Item(chart.Groceries.Id, 2026, 3, 100));
        await user.CreateEntryAsync(new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero), Dr(chart.Groceries.Id, 1), Cr(chart.Cash.Id, 1));
        await user.CreateEntryAsync(new DateTimeOffset(2026, 3, 31, 23, 59, 59, TimeSpan.Zero), Dr(chart.Groceries.Id, 2), Cr(chart.Cash.Id, 2));
        await user.CreateEntryAsync(new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero), Dr(chart.Groceries.Id, 4), Cr(chart.Cash.Id, 4));

        var summary = await GetSummaryAsync(user, 2026, 3);

        Assert.Equal(3m, Assert.Single(summary).ActualAmount);
    }

    [Fact]
    public async Task Summary_OverBudget_PercentageAbove100()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await UpsertAsync(user, Item(chart.Groceries.Id, 2026, 3, 100));
        await user.CreateEntryAsync(Utc(2026, 3, 2), Dr(chart.Groceries.Id, 250), Cr(chart.Cash.Id, 250));

        var item = Assert.Single(await GetSummaryAsync(user, 2026, 3));

        Assert.Equal(250m, item.Percentage);
    }

    [Fact]
    public async Task Summary_ZeroBudgetWithSpending_Is100Percent()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await UpsertAsync(user, Item(chart.Groceries.Id, 2026, 3, 0), Item(chart.Transport.Id, 2026, 3, 0));
        await user.CreateEntryAsync(Utc(2026, 3, 2), Dr(chart.Groceries.Id, 10), Cr(chart.Cash.Id, 10));

        var summary = await GetSummaryAsync(user, 2026, 3);

        Assert.Equal(100m, summary.Single(s => s.GroupId == chart.Groceries.GroupId).Percentage);
        Assert.Equal(0m, summary.Single(s => s.GroupId == chart.Transport.GroupId).Percentage);
    }

    [Fact]
    public async Task Summary_NoBudgets_ReturnsEmptyEvenWithSpending()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(Utc(2026, 3, 2), Dr(chart.Groceries.Id, 10), Cr(chart.Cash.Id, 10));

        Assert.Empty(await GetSummaryAsync(user, 2026, 3));
    }

    [Fact]
    public async Task Overview_TotalsBudgetSpendingAndIncome()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await UpsertAsync(user, Item(chart.Groceries.Id, 2026, 3, 400), Item(chart.Transport.Id, 2026, 3, 100));
        await user.CreateEntryAsync(Utc(2026, 3, 1), Dr(chart.Cash.Id, 2000), Cr(chart.Salary.Id, 2000));
        await user.CreateEntryAsync(Utc(2026, 3, 2), Dr(chart.Groceries.Id, 120), Cr(chart.Cash.Id, 120));
        // An expense with no budget still counts as spending.
        var other = await user.CreateAccountAsync("Salidas", NatureType.Expense);
        await user.CreateEntryAsync(Utc(2026, 3, 3), Dr(other.Id, 80), Cr(chart.Card.Id, 80));
        await user.CreateEntryAsync(Utc(2026, 4, 3), Dr(other.Id, 999), Cr(chart.Card.Id, 999));

        var overview = await GetOverviewAsync(user, 2026, 3);

        Assert.Equal(500m, overview.TotalBudgeted);
        Assert.Equal(200m, overview.TotalActual);
        Assert.Equal(2000m, overview.TotalIncome);
    }

    [Fact]
    public async Task Overview_EmptyMonth_ReturnsZeros()
    {
        var user = await api.CreateUserAsync();

        var overview = await GetOverviewAsync(user, 2026, 3);

        Assert.Equal(0m, overview.TotalBudgeted);
        Assert.Equal(0m, overview.TotalActual);
        Assert.Equal(0m, overview.TotalIncome);
    }

    [Fact]
    public async Task SummaryAndOverview_IgnoreClosingEntries()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var month = InPreviousMonth();
        await UpsertAsync(user, Item(chart.Groceries.Id, month.Year, month.Month, 100));
        await user.CreateEntryAsync(month, Dr(chart.Cash.Id, 500), Cr(chart.Salary.Id, 500));
        await user.CreateEntryAsync(month, Dr(chart.Groceries.Id, 60), Cr(chart.Cash.Id, 60));
        Assert.Equal(HttpStatusCode.Created, (await user.Client.PostAsync("/api/entry/close-month", null)).StatusCode);

        var summary = await GetSummaryAsync(user, month.Year, month.Month);
        var overview = await GetOverviewAsync(user, month.Year, month.Month);

        Assert.Equal(60m, Assert.Single(summary).ActualAmount);
        Assert.Equal(60m, overview.TotalActual);
        Assert.Equal(500m, overview.TotalIncome);
    }

    [Fact]
    public async Task SummaryAndOverview_NetRefundsLikeTheIncomeStatement()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await UpsertAsync(user, Item(chart.Groceries.Id, 2026, 3, 100));
        await user.CreateEntryAsync(Utc(2026, 3, 2), Dr(chart.Groceries.Id, 80), Cr(chart.Cash.Id, 80));
        await user.CreateEntryAsync(Utc(2026, 3, 3), Dr(chart.Cash.Id, 30), Cr(chart.Groceries.Id, 30));

        var summary = await GetSummaryAsync(user, 2026, 3);
        var overview = await GetOverviewAsync(user, 2026, 3);
        var statement = await (await user.Client.GetAsync("/api/report/income-statement?year=2026&month=3")).ReadData<IncomeStatementDto>();

        Assert.Equal(50m, statement.TotalExpenses);
        Assert.Equal(50m, Assert.Single(summary).ActualAmount);
        Assert.Equal(50m, overview.TotalActual);
    }

    [Theory]
    [InlineData("/api/budget/summary?year=2026&month=13")]
    [InlineData("/api/budget/summary")]
    [InlineData("/api/budget/overview?year=2026&month=0")]
    [InlineData("/api/budget/overview?year=0&month=1")]
    public async Task SummaryOrOverview_InvalidPeriod_Returns400(string url)
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.GetAsync(url);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---- Future months ----

    // Budgets can be set ahead of time: a future month is edited, replicated and reported like
    // any other, with nothing spent yet.
    [Fact]
    public async Task FutureMonths_CanBeBudgetedEditedAndReplicated()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var first = DateTime.UtcNow.AddMonths(2);
        var second = first.AddMonths(1);
        // Spending this month doesn't count for the future one.
        await user.CreateEntryAsync(DateTimeOffset.UtcNow, Dr(chart.Groceries.Id, 70), Cr(chart.Cash.Id, 70));

        Assert.Equal(HttpStatusCode.OK, (await UpsertAsync(user, Item(chart.Groceries.Id, first.Year, first.Month, 500))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await UpsertAsync(user, Item(chart.Groceries.Id, first.Year, first.Month, 650))).StatusCode);
        var replicate = await user.Client.PostAsync($"/api/budget/replicate-previous?year={second.Year}&month={second.Month}", null);

        Assert.Equal(HttpStatusCode.OK, replicate.StatusCode);
        Assert.Equal(650m, Assert.Single(await GetBudgetsAsync(user, first.Year, first.Month)).Amount);
        Assert.Equal(650m, Assert.Single(await GetBudgetsAsync(user, second.Year, second.Month)).Amount);
        var summary = Assert.Single(await GetSummaryAsync(user, first.Year, first.Month));
        Assert.Equal(650m, summary.BudgetedAmount);
        Assert.Equal(0m, summary.ActualAmount);
        var overview = await GetOverviewAsync(user, second.Year, second.Month);
        Assert.Equal(650m, overview.TotalBudgeted);
        Assert.Equal(0m, overview.TotalActual);
    }

    // ---- Replicate previous month ----

    [Fact]
    public async Task ReplicatePrevious_CopiesEveryRowIntoTheTargetMonth()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await UpsertAsync(user, Item(chart.Groceries.Id, 2026, 3, 400), Item(chart.Transport.Id, 2026, 3, 100));

        var response = await user.Client.PostAsync("/api/budget/replicate-previous?year=2026&month=4", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var april = await GetBudgetsAsync(user, 2026, 4);
        Assert.Equal(2, april.Count);
        Assert.Equal(400m, april.Single(b => b.GroupId == chart.Groceries.GroupId).Amount);
        Assert.Equal(100m, april.Single(b => b.GroupId == chart.Transport.GroupId).Amount);
        // The source month is left as it was.
        Assert.Equal(2, (await GetBudgetsAsync(user, 2026, 3)).Count);
    }

    [Fact]
    public async Task ReplicatePrevious_January_CopiesDecemberOfPreviousYear()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await UpsertAsync(user, Item(chart.Groceries.Id, 2025, 12, 321));

        var response = await user.Client.PostAsync("/api/budget/replicate-previous?year=2026&month=1", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(321m, Assert.Single(await GetBudgetsAsync(user, 2026, 1)).Amount);
    }

    [Fact]
    public async Task ReplicatePrevious_NoPreviousBudget_Returns400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await UpsertAsync(user, Item(chart.Groceries.Id, 2026, 2, 100));

        var response = await user.Client.PostAsync("/api/budget/replicate-previous?year=2026&month=4", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await GetBudgetsAsync(user, 2026, 4));
    }

    [Fact]
    public async Task ReplicatePrevious_TargetAlreadyHasBudget_Returns400AndKeepsIt()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await UpsertAsync(user, Item(chart.Groceries.Id, 2026, 3, 400), Item(chart.Groceries.Id, 2026, 4, 50));

        var response = await user.Client.PostAsync("/api/budget/replicate-previous?year=2026&month=4", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(50m, Assert.Single(await GetBudgetsAsync(user, 2026, 4)).Amount);
    }

    [Theory]
    [InlineData(2026, 13)]
    [InlineData(2026, 0)]
    [InlineData(0, 5)]
    public async Task ReplicatePrevious_InvalidPeriod_Returns400(int year, int month)
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.PostAsync($"/api/budget/replicate-previous?year={year}&month={month}", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Endpoints_WithoutToken_Return401()
    {
        var anonymous = api.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/budget?year=2026&month=3")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostJson("/api/budget/bulk", Array.Empty<object>())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.DeleteAsync($"/api/budget/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync("/api/budget/replicate-previous?year=2026&month=3", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/budget/summary?year=2026&month=3")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/budget/overview?year=2026&month=3")).StatusCode);
    }
}
