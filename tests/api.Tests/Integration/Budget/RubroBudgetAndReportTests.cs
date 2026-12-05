using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using api.DTOs;
using api.Models.Enums;
using api.Tests.Integration.Accounting;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.Accounting.AccountingApi;
using static api.Tests.Integration.Budget.BudgetTests;
using static api.Tests.Integration.Reports.ReportTests;

namespace api.Tests.Integration.Budget;

// Budgets and reports by rubro: a rubro adds up its accounts.
[Collection(ApiCollection.Name)]
public class RubroBudgetAndReportTests(ApiFactory api)
{
    private sealed record Food(AccountGroupResponseDto Group, AccountResponseDto Butcher, AccountResponseDto Greengrocer, AccountResponseDto Cash, AccountResponseDto Salary);

    // Rubro Alimentos with Carnicería (100 + 20 in March) and Verdulería (30 in March, 999 in April).
    private static async Task<Food> ArrangeFoodAsync(TestUser user)
    {
        var group = await user.CreateGroupAsync("Alimentos", NatureType.Expense);
        var butcher = await user.CreateAccountAsync("Carnicería", NatureType.Expense, group.Id);
        var greengrocer = await user.CreateAccountAsync("Verdulería", NatureType.Expense, group.Id);
        var cash = await user.CreateAccountAsync("Caja", NatureType.Asset);
        var salary = await user.CreateAccountAsync("Sueldo", NatureType.Income);
        await user.CreateEntryAsync(Utc(2026, 3, 1), Dr(cash.Id, 1000), Cr(salary.Id, 1000));
        await user.CreateEntryAsync(Utc(2026, 3, 2), Dr(butcher.Id, 100), Cr(cash.Id, 100));
        await user.CreateEntryAsync(Utc(2026, 3, 3), Dr(butcher.Id, 20), Dr(greengrocer.Id, 30), Cr(cash.Id, 50));
        await user.CreateEntryAsync(Utc(2026, 4, 3), Dr(greengrocer.Id, 999), Cr(cash.Id, 999));
        return new Food(group, butcher, greengrocer, cash, salary);
    }

    private static async Task<List<BudgetSummaryItemDto>> SummaryAsync(TestUser user, int year, int month) =>
        await (await user.Client.GetAsync($"/api/budget/summary?year={year}&month={month}")).ReadData<List<BudgetSummaryItemDto>>();

    // ---- Budgets ----

    [Fact]
    public async Task Summary_RubroBudget_AddsUpItsAccounts()
    {
        var user = await api.CreateUserAsync();
        var food = await ArrangeFoodAsync(user);
        await UpsertAsync(user, Item(food.Group.Id, 2026, 3, 200));

        var item = Assert.Single(await SummaryAsync(user, 2026, 3));

        Assert.Equal(food.Group.Id, item.GroupId);
        Assert.Equal("Alimentos", item.GroupName);
        Assert.Equal(200m, item.BudgetedAmount);
        Assert.Equal(150m, item.ActualAmount);
        Assert.Equal(75m, item.Percentage);
        Assert.Equal(2, item.Accounts.Count);
        Assert.Equal(120m, item.Accounts.Single(a => a.AccountId == food.Butcher.Id).Amount);
        Assert.Equal("Verdulería", item.Accounts.Single(a => a.AccountId == food.Greengrocer.Id).AccountName);
    }

    [Fact]
    public async Task Upsert_IncomeRubro_Returns400()
    {
        var user = await api.CreateUserAsync();
        var income = await user.CreateGroupAsync("Ingresos", NatureType.Income);

        var response = await UpsertAsync(user, Item(income.Id, 2026, 3, 10));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Upsert_AccountIdInsteadOfRubro_Returns400()
    {
        var user = await api.CreateUserAsync();
        var food = await ArrangeFoodAsync(user);

        var response = await UpsertAsync(user, Item(food.Butcher.Id, 2026, 3, 10));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await GetBudgetsAsync(user, 2026, 3));
    }

    [Fact]
    public async Task Merge_AddsBudgetsOfTheSameMonthAndMovesTheRest()
    {
        var user = await api.CreateUserAsync();
        var butcher = await user.CreateAccountAsync("Carnicería", NatureType.Expense);
        var food = await user.CreateGroupAsync("Alimentos", NatureType.Expense);
        await UpsertAsync(user, Item(butcher.GroupId, 2026, 3, 100), Item(butcher.GroupId, 2026, 4, 40), Item(food.Id, 2026, 3, 250));

        var response = await user.Client.PostJson($"/api/account-group/{butcher.GroupId}/merge", new { targetGroupId = food.Id });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var march = Assert.Single(await GetBudgetsAsync(user, 2026, 3));
        Assert.Equal((food.Id, 350m), (march.GroupId, march.Amount));
        var april = Assert.Single(await GetBudgetsAsync(user, 2026, 4));
        Assert.Equal((food.Id, 40m), (april.GroupId, april.Amount));
    }

    [Fact]
    public async Task Merge_SumAboveTheLimit_Returns400AndChangesNothing()
    {
        var user = await api.CreateUserAsync();
        var source = await user.CreateGroupAsync("A", NatureType.Expense);
        var target = await user.CreateGroupAsync("B", NatureType.Expense);
        await UpsertAsync(user, Item(source.Id, 2026, 3, global::api.Services.Money.Max), Item(target.Id, 2026, 3, 1));

        var response = await user.Client.PostJson($"/api/account-group/{source.Id}/merge", new { targetGroupId = target.Id });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(2, (await GetBudgetsAsync(user, 2026, 3)).Count);
        Assert.Equal(2, (await user.GetGroupsAsync()).Count);
    }

    [Fact]
    public async Task DeleteGroup_WithBudgets_Returns409()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync("Alimentos", NatureType.Expense);
        await UpsertAsync(user, Item(group.Id, 2026, 3, 100));

        var response = await user.Client.DeleteAsync($"/api/account-group/{group.Id}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Single(await user.GetGroupsAsync());
    }

    [Fact]
    public async Task MoveAccount_BudgetsStayWithTheRubro()
    {
        var user = await api.CreateUserAsync();
        var food = await ArrangeFoodAsync(user);
        var other = await user.CreateGroupAsync("Otros", NatureType.Expense);
        await UpsertAsync(user, Item(food.Group.Id, 2026, 3, 200));

        await user.Client.PutAsJsonAsync($"/api/account/{food.Butcher.Id}", new { name = "Carnicería", groupId = other.Id }, Json.Options);

        var item = Assert.Single(await SummaryAsync(user, 2026, 3));
        Assert.Equal(food.Group.Id, item.GroupId);
        Assert.Equal(30m, item.ActualAmount);
    }

    // ---- Reports ----

    [Fact]
    public async Task IncomeStatement_GroupsAccountsByRubro()
    {
        var user = await api.CreateUserAsync();
        var food = await ArrangeFoodAsync(user);

        var report = await IncomeStatementAsync(user, 2026, 3);

        var line = Assert.Single(report.Expenses);
        Assert.Equal((food.Group.Id, "Alimentos", 150m), (line.GroupId, line.GroupName, line.Amount));
        Assert.Equal([("Carnicería", 120m), ("Verdulería", 30m)], line.Accounts.Select(a => (a.AccountName, a.Amount)));
        Assert.Equal(150m, report.TotalExpenses);
        Assert.Equal(1000m, Assert.Single(report.Income).Amount);
    }

    [Fact]
    public async Task BalanceSheet_GroupsAccountsByRubro()
    {
        var user = await api.CreateUserAsync();
        var banks = await user.CreateGroupAsync("Bancos", NatureType.Asset);
        var galicia = await user.CreateAccountAsync("Galicia", NatureType.Asset, banks.Id);
        var nacion = await user.CreateAccountAsync("Nación", NatureType.Asset, banks.Id);
        var capital = await user.CreateAccountAsync("Capital", NatureType.Equity);
        await user.CreateEntryAsync(Utc(2026, 3, 1), Dr(galicia.Id, 700), Dr(nacion.Id, 300), Cr(capital.Id, 1000));

        var report = await BalanceSheetAsync(user, 2026);

        var line = Assert.Single(report.Assets);
        Assert.Equal((banks.Id, 1000m), (line.GroupId, line.Amount));
        Assert.Equal(2, line.Accounts.Count);
        Assert.Equal(1000m, report.TotalAssets);
    }

    [Fact]
    public async Task ExpenseTrend_ByRubro_AddsUpItsAccounts()
    {
        var user = await api.CreateUserAsync();
        var food = await ArrangeFoodAsync(user);
        var other = await user.CreateAccountAsync("Transporte", NatureType.Expense);
        await user.CreateEntryAsync(Utc(2026, 3, 9), Dr(other.Id, 5000), Cr(food.Cash.Id, 5000));

        var trend = await ExpenseTrendAsync(user, $"year=2026&month=4&months=2&groupId={food.Group.Id}");

        Assert.Equal([150m, 999m], trend.Select(t => t.Amount));
    }

    [Fact]
    public async Task ExpenseTrend_AccountAndRubroTogether_Returns400()
    {
        var user = await api.CreateUserAsync();
        var food = await ArrangeFoodAsync(user);

        var response = await user.Client.GetAsync($"/api/report/expense-trend?year=2026&month=3&accountId={food.Butcher.Id}&groupId={food.Group.Id}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ExpenseTrend_RubroOfAnotherUser_ReturnsZeros()
    {
        var owner = await api.CreateUserAsync();
        var other = await api.CreateUserAsync();
        var food = await ArrangeFoodAsync(owner);

        var trend = await ExpenseTrendAsync(other, $"year=2026&month=3&months=1&groupId={food.Group.Id}");

        Assert.Equal(0m, Assert.Single(trend).Amount);
    }

    [Fact]
    public async Task Movements_ByRubro_ListsEveryAccountWithItsName()
    {
        var user = await api.CreateUserAsync();
        var food = await ArrangeFoodAsync(user);

        var movements = await (await user.Client.GetAsync($"/api/report/account-movements?groupId={food.Group.Id}&year=2026&month=3")).ReadData<List<AccountMovementDto>>();

        Assert.Equal(3, movements.Count);
        Assert.Equal(2, movements.Count(m => m.AccountName == "Carnicería"));
        Assert.Equal(30m, movements.Single(m => m.AccountId == food.Greengrocer.Id).Amount);
    }

    [Fact]
    public async Task Movements_RubroOfAnotherUser_Returns404()
    {
        var owner = await api.CreateUserAsync();
        var other = await api.CreateUserAsync();
        var food = await ArrangeFoodAsync(owner);

        var response = await other.Client.GetAsync($"/api/report/account-movements?groupId={food.Group.Id}&year=2026&month=3");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Movements_NeitherOrBothFilters_Returns400(bool both)
    {
        var user = await api.CreateUserAsync();
        var food = await ArrangeFoodAsync(user);
        var query = both ? $"accountId={food.Butcher.Id}&groupId={food.Group.Id}&" : "";

        var response = await user.Client.GetAsync($"/api/report/account-movements?{query}year=2026&month=3");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---- MCP ----

    private static T Read<T>(object result) => JsonSerializer.SerializeToElement(result, Json.Options).Deserialize<T>(Json.Options)!;

    [Fact]
    public async Task Mcp_RubroReportsAndBudgetsMatchRest()
    {
        var user = await api.CreateUserAsync();
        var food = await ArrangeFoodAsync(user);
        using var mcp = new McpSession(api, user.Id);

        var set = await mcp.Budgets.SetBudgets(2026, 3, [new global::api.Mcp.BudgetInput { GroupId = food.Group.Id, Amount = 300 }]);
        var movements = Read<List<AccountMovementDto>>(await mcp.Reports.GetAccountMovements(null, food.Group.Id, 2026, 3));
        var trend = Read<List<MonthlyAmountDto>>(await mcp.Reports.GetExpenseTrend(2026, 3, 1, null, food.Group.Id));
        var statement = Read<IncomeStatementDto>(await mcp.Reports.GetIncomeStatement(2026, 3));

        Assert.Equal(food.Group.Id, Assert.Single(Assert.IsType<List<BudgetResponseDto>>(set)).GroupId);
        Assert.Equal(3, movements.Count);
        Assert.Equal(150m, Assert.Single(trend).Amount);
        Assert.Equal(2, Assert.Single(statement.Expenses).Accounts.Count);
    }

    [Fact]
    public async Task Mcp_MovementsWithBothFilters_ReturnsValidationError()
    {
        var user = await api.CreateUserAsync();
        var food = await ArrangeFoodAsync(user);
        using var mcp = new McpSession(api, user.Id);

        var result = await mcp.Reports.GetAccountMovements(food.Butcher.Id, food.Group.Id, 2026, 3);

        Assert.StartsWith("Validation error:", Assert.IsType<string>(result));
    }
}
