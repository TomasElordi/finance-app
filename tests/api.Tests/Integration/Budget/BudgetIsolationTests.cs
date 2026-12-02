using System.Net;
using api.DTOs;
using api.Tests.Integration.Accounting;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.Accounting.AccountingApi;
using static api.Tests.Integration.Budget.BudgetTests;

namespace api.Tests.Integration.Budget;

// User B must never see, change, delete or budget user A's budgets and accounts.
[Collection(ApiCollection.Name)]
public class BudgetIsolationTests(ApiFactory api)
{
    private async Task<(TestUser A, Chart ChartA, BudgetResponseDto BudgetA, TestUser B, Chart ChartB)> ArrangeAsync()
    {
        var a = await api.CreateUserAsync();
        var chartA = await a.CreateChartAsync();
        var budgetA = (await (await UpsertAsync(a, Item(chartA.Groceries.Id, 2026, 3, 500))).ReadData<List<BudgetResponseDto>>()).Single();
        await a.CreateEntryAsync(Utc(2026, 3, 2), Dr(chartA.Groceries.Id, 100), Cr(chartA.Cash.Id, 100));
        await a.CreateEntryAsync(Utc(2026, 3, 1), Dr(chartA.Cash.Id, 900), Cr(chartA.Salary.Id, 900));
        var b = await api.CreateUserAsync();
        var chartB = await b.CreateChartAsync();
        return (a, chartA, budgetA, b, chartB);
    }

    private static async Task AssertBudgetOfAUntouchedAsync(TestUser a, BudgetResponseDto budgetA)
    {
        var budget = Assert.Single(await GetBudgetsAsync(a, 2026, 3));
        Assert.Equal(budgetA.Id, budget.Id);
        Assert.Equal(500m, budget.Amount);
    }

    [Fact]
    public async Task Get_DoesNotListOtherUsersBudgets()
    {
        var (_, _, _, b, _) = await ArrangeAsync();

        Assert.Empty(await GetBudgetsAsync(b, 2026, 3));
    }

    [Fact]
    public async Task SummaryAndOverview_DoNotIncludeOtherUsersData()
    {
        var (_, _, _, b, _) = await ArrangeAsync();

        var summary = await (await b.Client.GetAsync("/api/budget/summary?year=2026&month=3")).ReadData<List<BudgetSummaryItemDto>>();
        var overview = await (await b.Client.GetAsync("/api/budget/overview?year=2026&month=3")).ReadData<BudgetOverviewDto>();

        Assert.Empty(summary);
        Assert.Equal(0m, overview.TotalBudgeted);
        Assert.Equal(0m, overview.TotalActual);
        Assert.Equal(0m, overview.TotalIncome);
    }

    [Fact]
    public async Task Upsert_WithOtherUsersAccount_Returns400AndCreatesNothing()
    {
        var (a, chartA, budgetA, b, _) = await ArrangeAsync();

        var response = await UpsertAsync(b, Item(chartA.Groceries.Id, 2026, 3, 1));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await GetBudgetsAsync(b, 2026, 3));
        await AssertBudgetOfAUntouchedAsync(a, budgetA);
    }

    [Fact]
    public async Task Upsert_MixingOwnAndOtherUsersAccount_Returns400()
    {
        var (a, chartA, budgetA, b, chartB) = await ArrangeAsync();

        var response = await UpsertAsync(b, Item(chartB.Groceries.Id, 2026, 3, 10), Item(chartA.Transport.Id, 2026, 3, 10));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await GetBudgetsAsync(b, 2026, 3));
        await AssertBudgetOfAUntouchedAsync(a, budgetA);
    }

    [Fact]
    public async Task Upsert_OwnAccountSamePeriodAsOtherUser_CreatesSeparateRow()
    {
        var (a, _, budgetA, b, chartB) = await ArrangeAsync();

        var created = (await (await UpsertAsync(b, Item(chartB.Groceries.Id, 2026, 3, 77))).ReadData<List<BudgetResponseDto>>()).Single();

        Assert.NotEqual(budgetA.Id, created.Id);
        await AssertBudgetOfAUntouchedAsync(a, budgetA);
    }

    [Fact(Skip = "BUG: deleting another user's budget returns 403, which confirms the id exists; it should be 404 like any unknown id (BudgetService.cs:108-109; MCP delete_budget answers \"Forbidden\" too)")]
    public async Task Delete_OtherUsersBudget_Returns404()
    {
        var (_, _, budgetA, b, _) = await ArrangeAsync();

        var response = await b.Client.DeleteAsync($"/api/budget/{budgetA.Id}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Delete_OtherUsersBudget_IsRejectedAndKept()
    {
        var (a, _, budgetA, b, _) = await ArrangeAsync();

        var response = await b.Client.DeleteAsync($"/api/budget/{budgetA.Id}");

        Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden, $"Got {(int)response.StatusCode}");
        await AssertBudgetOfAUntouchedAsync(a, budgetA);
    }

    [Fact]
    public async Task ReplicatePrevious_DoesNotCopyOtherUsersBudgets()
    {
        var (a, _, _, b, _) = await ArrangeAsync();

        var response = await b.Client.PostAsync("/api/budget/replicate-previous?year=2026&month=4", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await GetBudgetsAsync(b, 2026, 4));
        Assert.Empty(await GetBudgetsAsync(a, 2026, 4));
    }

    [Fact]
    public async Task ReplicatePrevious_TargetHasOnlyOtherUsersBudget_StillReplicates()
    {
        var (a, chartA, _, b, chartB) = await ArrangeAsync();
        await UpsertAsync(a, Item(chartA.Groceries.Id, 2026, 4, 1));
        await UpsertAsync(b, Item(chartB.Groceries.Id, 2026, 3, 250));

        var response = await b.Client.PostAsync("/api/budget/replicate-previous?year=2026&month=4", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(250m, Assert.Single(await GetBudgetsAsync(b, 2026, 4)).Amount);
        Assert.Equal(1m, Assert.Single(await GetBudgetsAsync(a, 2026, 4)).Amount);
    }
}
