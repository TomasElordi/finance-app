using System.Net;
using System.Text.Json;
using api.DTOs;
using api.Mcp;
using api.Models.Enums;
using api.Tests.Integration.Accounting;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.Accounting.AccountingApi;
using static api.Tests.Integration.Budget.BudgetTests;

namespace api.Tests.Integration.Budget;

// The MCP budget tools (BudgetTools), and parity with the REST endpoints.
[Collection(ApiCollection.Name)]
public class BudgetMcpTests(ApiFactory api)
{
    private static BudgetInput In(Guid accountId, decimal amount) => new() { AccountId = accountId, Amount = amount };

    [Fact]
    public async Task SetBudgets_Valid_CreatesThenReplacesAmounts()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        using var mcp = new McpSession(api, user.Id);

        var created = Assert.IsType<List<BudgetResponseDto>>(await mcp.Budgets.SetBudgets(2026, 3, [In(chart.Groceries.Id, 400), In(chart.Transport.Id, 100)]));
        var updated = Assert.IsType<List<BudgetResponseDto>>(await mcp.Budgets.SetBudgets(2026, 3, [In(chart.Groceries.Id, 450)]));

        Assert.Equal(2, created.Count);
        Assert.Equal(created.Single(b => b.GroupId == chart.Groceries.GroupId).Id, updated.Single().Id);
        var budgets = await GetBudgetsAsync(user, 2026, 3);
        Assert.Equal(450m, budgets.Single(b => b.GroupId == chart.Groceries.GroupId).Amount);
        Assert.Equal(100m, budgets.Single(b => b.GroupId == chart.Transport.GroupId).Amount);
    }

    [Fact]
    public async Task SetBudgets_SameAccountTwice_ReturnsValidationError()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        using var mcp = new McpSession(api, user.Id);

        var result = await mcp.Budgets.SetBudgets(2026, 3, [In(chart.Groceries.Id, 1), In(chart.Groceries.Id, 2)]);

        Assert.StartsWith("Validation error:", Assert.IsType<string>(result));
        Assert.Empty(await GetBudgetsAsync(user, 2026, 3));
    }

    public static TheoryData<string> InvalidInputs => ["negative amount", "month 0", "month 13", "year 1999", "year 2101", "empty", "income account", "unknown account", "other user's account"];

    [Theory]
    [MemberData(nameof(InvalidInputs))]
    public async Task SetBudgets_InvalidInput_RejectedByBothRestAndMcp(string scenario)
    {
        var other = await api.CreateUserAsync();
        var otherAccount = await other.CreateAccountAsync("Ajena", NatureType.Expense);
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var (year, month, items) = scenario switch
        {
            "negative amount" => (2026, 3, new[] { (chart.Groceries.Id, -1m) }),
            "month 0" => (2026, 0, [(chart.Groceries.Id, 1m)]),
            "month 13" => (2026, 13, [(chart.Groceries.Id, 1m)]),
            "year 1999" => (1999, 3, [(chart.Groceries.Id, 1m)]),
            "year 2101" => (2101, 3, [(chart.Groceries.Id, 1m)]),
            "empty" => (2026, 3, []),
            "income account" => (2026, 3, [(chart.Salary.Id, 1m)]),
            "unknown account" => (2026, 3, [(Guid.NewGuid(), 1m)]),
            "other user's account" => (2026, 3, [(otherAccount.Id, 1m)]),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        };
        using var mcp = new McpSession(api, user.Id);

        var viaRest = await UpsertAsync(user, items.Select(i => Item(i.Item1, year, month, i.Item2)).ToArray());
        var viaMcp = await mcp.Budgets.SetBudgets(year, month, items.Select(i => In(i.Item1, i.Item2)).ToList());

        Assert.Equal(HttpStatusCode.BadRequest, viaRest.StatusCode);
        Assert.StartsWith("Validation error:", Assert.IsType<string>(viaMcp));
        Assert.Empty(await GetBudgetsAsync(user, 2026, 3));
    }

    [Fact]
    public async Task ListBudgets_ReturnsOnlyOwnRowsOfTheMonth()
    {
        var a = await api.CreateUserAsync();
        var chartA = await a.CreateChartAsync();
        await UpsertAsync(a, Item(chartA.Groceries.Id, 2026, 3, 500));
        var b = await api.CreateUserAsync();
        var chartB = await b.CreateChartAsync();
        await UpsertAsync(b, Item(chartB.Groceries.Id, 2026, 3, 70), Item(chartB.Groceries.Id, 2026, 4, 80));
        using var mcp = new McpSession(api, b.Id);

        var rows = Assert.IsType<List<BudgetResponseDto>>(await mcp.Budgets.ListBudgets(2026, 3));

        var row = Assert.Single(rows);
        Assert.Equal((chartB.Groceries.Id, chartB.Groceries.GroupId), (row.AccountId, row.GroupId));
        Assert.Equal(70m, row.Amount);
    }

    [Theory]
    [InlineData(2026, 13)]
    [InlineData(2026, 0)]
    [InlineData(1999, 1)]
    public async Task ReadTools_InvalidPeriod_ReturnValidationError(int year, int month)
    {
        var user = await api.CreateUserAsync();
        using var mcp = new McpSession(api, user.Id);

        Assert.StartsWith("Validation error:", Assert.IsType<string>(await mcp.Budgets.ListBudgets(year, month)));
        Assert.StartsWith("Validation error:", Assert.IsType<string>(await mcp.Budgets.GetBudget(year, month)));
        Assert.StartsWith("Validation error:", Assert.IsType<string>(await mcp.Budgets.ReplicatePreviousBudget(year, month)));
    }

    [Fact]
    public async Task GetBudget_ReturnsOverviewAndPerRubroStatusMatchingRest()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await UpsertAsync(user, Item(chart.Groceries.Id, 2026, 3, 200));
        await user.CreateEntryAsync(Utc(2026, 3, 1), Dr(chart.Cash.Id, 1000), Cr(chart.Salary.Id, 1000));
        await user.CreateEntryAsync(Utc(2026, 3, 2), Dr(chart.Groceries.Id, 50), Cr(chart.Cash.Id, 50));
        using var mcp = new McpSession(api, user.Id);

        var result = await mcp.Budgets.GetBudget(2026, 3);

        // Anonymous object: read it the way an MCP client would, as JSON.
        var json = JsonSerializer.SerializeToElement(result, Json.Options);
        Assert.Equal(2026, json.GetProperty("year").GetInt32());
        Assert.Equal(3, json.GetProperty("month").GetInt32());
        var overview = json.GetProperty("overview").Deserialize<BudgetOverviewDto>(Json.Options)!;
        var rubros = json.GetProperty("rubros").Deserialize<List<BudgetSummaryItemDto>>(Json.Options)!;
        Assert.Equal(200m, overview.TotalBudgeted);
        Assert.Equal(50m, overview.TotalActual);
        Assert.Equal(1000m, overview.TotalIncome);
        var item = Assert.Single(rubros);
        Assert.Equal(25m, item.Percentage);
        var line = Assert.Single(item.Accounts);
        Assert.Equal((200m, 50m, 25m), (line.BudgetedAmount, line.ActualAmount, line.Percentage));

        var restSummary = await (await user.Client.GetAsync("/api/budget/summary?year=2026&month=3")).ReadData<List<BudgetSummaryItemDto>>();
        Assert.Equal(restSummary.Single().ActualAmount, item.ActualAmount);
    }

    [Fact]
    public async Task ReplicatePreviousBudget_CopiesAndThenRefusesSecondTime()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await UpsertAsync(user, Item(chart.Groceries.Id, 2026, 3, 300));

        object first, second;
        using (var mcp = new McpSession(api, user.Id)) first = await mcp.Budgets.ReplicatePreviousBudget(2026, 4);
        using (var mcp = new McpSession(api, user.Id)) second = await mcp.Budgets.ReplicatePreviousBudget(2026, 4);

        Assert.Single(Assert.IsType<List<BudgetResponseDto>>(first));
        Assert.StartsWith("Validation error:", Assert.IsType<string>(second));
        Assert.Equal(300m, Assert.Single(await GetBudgetsAsync(user, 2026, 4)).Amount);
    }

    [Fact]
    public async Task DeleteBudget_OwnUnknownAndOtherUsers()
    {
        var a = await api.CreateUserAsync();
        var chartA = await a.CreateChartAsync();
        var budgetA = (await (await UpsertAsync(a, Item(chartA.Groceries.Id, 2026, 3, 500))).ReadData<List<BudgetResponseDto>>()).Single();
        var b = await api.CreateUserAsync();
        var chartB = await b.CreateChartAsync();
        var budgetB = (await (await UpsertAsync(b, Item(chartB.Groceries.Id, 2026, 3, 5))).ReadData<List<BudgetResponseDto>>()).Single();
        using var mcp = new McpSession(api, b.Id);

        var foreign = Assert.IsType<string>(await mcp.Budgets.DeleteBudget(budgetA.Id));
        var unknown = Assert.IsType<string>(await mcp.Budgets.DeleteBudget(Guid.NewGuid()));
        var own = Assert.IsType<string>(await mcp.Budgets.DeleteBudget(budgetB.Id));

        Assert.True(foreign.StartsWith("Not found:") || foreign.StartsWith("Forbidden:"), foreign);
        Assert.StartsWith("Not found:", unknown);
        Assert.Equal("Budget deleted.", own);
        Assert.Single(await GetBudgetsAsync(a, 2026, 3));
        Assert.Empty(await GetBudgetsAsync(b, 2026, 3));
    }
}
