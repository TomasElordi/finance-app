using System.Net;
using System.Text.Json;
using api.DTOs;
using api.Tests.Integration.Accounting;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.Accounting.AccountingApi;
using static api.Tests.Integration.Reports.ReportTests;

namespace api.Tests.Integration.Reports;

// Reports only ever show the caller's own data, through REST and through the MCP tools,
// and both paths agree on results and on what they reject.
[Collection(ApiCollection.Name)]
public class ReportIsolationAndMcpTests(ApiFactory api)
{
    private async Task<(TestUser A, Chart ChartA, TestUser B, Chart ChartB)> ArrangeAsync()
    {
        var a = await api.CreateUserAsync();
        var chartA = await a.CreateChartAsync();
        await a.CreateEntryAsync(Utc(2026, 3, 1), Dr(chartA.Cash.Id, 1000), Cr(chartA.Salary.Id, 1000));
        await a.CreateEntryAsync(Utc(2026, 3, 2), Dr(chartA.Groceries.Id, 300), Cr(chartA.Cash.Id, 300));
        var b = await api.CreateUserAsync();
        var chartB = await b.CreateChartAsync();
        return (a, chartA, b, chartB);
    }

    private static T Read<T>(object result) => JsonSerializer.SerializeToElement(result, Json.Options).Deserialize<T>(Json.Options)!;

    // ---- Isolation (REST) ----

    [Fact]
    public async Task IncomeStatement_DoesNotIncludeOtherUsersEntries()
    {
        var (_, _, b, chartB) = await ArrangeAsync();
        await b.CreateEntryAsync(Utc(2026, 3, 5), Dr(chartB.Transport.Id, 7), Cr(chartB.Cash.Id, 7));

        var report = await IncomeStatementAsync(b, 2026, 3);

        Assert.Empty(report.Income);
        Assert.Equal(7m, Assert.Single(report.Expenses).Amount);
        Assert.Equal(-7m, report.NetResult);
    }

    [Fact]
    public async Task BalanceSheet_DoesNotIncludeOtherUsersEntries()
    {
        var (_, _, b, _) = await ArrangeAsync();

        var report = await BalanceSheetAsync(b, 2026);

        Assert.Empty(report.Assets);
        Assert.Empty(report.Equity);
        Assert.Equal(0m, report.TotalAssets);
    }

    [Fact]
    public async Task ExpenseTrend_WithOtherUsersAccount_ShowsNothingOfTheirs()
    {
        var (_, chartA, b, _) = await ArrangeAsync();

        var response = await b.Client.GetAsync($"/api/report/expense-trend?year=2026&month=3&months=1&accountId={chartA.Groceries.Id}");

        Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.NotFound or HttpStatusCode.BadRequest,
            $"Got {(int)response.StatusCode}");
        if (response.StatusCode == HttpStatusCode.OK)
            Assert.All(await response.ReadData<List<MonthlyAmountDto>>(), m => Assert.Equal(0m, m.Amount));
    }

    [Fact]
    public async Task AccountMovements_WithOtherUsersAccount_ShowsNothingOfTheirs()
    {
        var (_, chartA, b, _) = await ArrangeAsync();

        var response = await b.Client.GetAsync($"/api/report/account-movements?accountId={chartA.Cash.Id}&year=2026&month=3");

        Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.NotFound or HttpStatusCode.BadRequest,
            $"Got {(int)response.StatusCode}");
        if (response.StatusCode == HttpStatusCode.OK)
            Assert.Empty(await response.ReadData<List<AccountMovementDto>>());
    }

    [Fact(Skip = "BUG: account-movements (and expense-trend) with another user's accountId answer 200 with an empty list instead of 404; no data leaks, but the id isn't checked against the caller (ReportService.cs:146-169, 116-126)")]
    public async Task AccountMovements_WithOtherUsersAccount_Returns404()
    {
        var (_, chartA, b, _) = await ArrangeAsync();

        var response = await b.Client.GetAsync($"/api/report/account-movements?accountId={chartA.Cash.Id}&year=2026&month=3");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---- MCP tools ----

    [Fact]
    public async Task GetIncomeStatement_MatchesRest()
    {
        var (a, _, _, _) = await ArrangeAsync();
        using var mcp = new McpSession(api, a.Id);

        var viaMcp = Read<IncomeStatementDto>(await mcp.Reports.GetIncomeStatement(2026, 3));
        var viaRest = await IncomeStatementAsync(a, 2026, 3);

        Assert.Equal(viaRest.TotalIncome, viaMcp.TotalIncome);
        Assert.Equal(viaRest.TotalExpenses, viaMcp.TotalExpenses);
        Assert.Equal(700m, viaMcp.NetResult);
    }

    [Fact]
    public async Task GetBalanceSheet_MatchesRest()
    {
        var (a, _, _, _) = await ArrangeAsync();
        using var mcp = new McpSession(api, a.Id);

        var viaMcp = Read<BalanceSheetDto>(await mcp.Reports.GetBalanceSheet(2026));
        var viaRest = await BalanceSheetAsync(a, 2026);

        Assert.Equal(viaRest.TotalAssets, viaMcp.TotalAssets);
        Assert.Equal(viaRest.TotalEquity, viaMcp.TotalEquity);
        Assert.Equal(700m, viaMcp.TotalAssets);
    }

    [Fact]
    public async Task GetExpenseTrend_MatchesRest()
    {
        var (a, chartA, _, _) = await ArrangeAsync();
        using var mcp = new McpSession(api, a.Id);

        var viaMcp = Read<List<MonthlyAmountDto>>(await mcp.Reports.GetExpenseTrend(2026, 3, 3, chartA.Groceries.Id));
        var viaRest = await ExpenseTrendAsync(a, $"year=2026&month=3&months=3&accountId={chartA.Groceries.Id}");

        Assert.Equal(viaRest.Select(m => (m.Year, m.Month, m.Amount)), viaMcp.Select(m => (m.Year, m.Month, m.Amount)));
        Assert.Equal(300m, viaMcp[^1].Amount);
    }

    [Fact]
    public async Task GetAccountMovements_MatchesRest()
    {
        var (a, chartA, _, _) = await ArrangeAsync();
        using var mcp = new McpSession(api, a.Id);

        var viaMcp = Read<List<AccountMovementDto>>(await mcp.Reports.GetAccountMovements(chartA.Cash.Id, 2026, 3));
        var viaRest = await MovementsAsync(a, chartA.Cash.Id, 2026, 3);

        Assert.Equal(viaRest.Select(m => (m.EntryId, m.Type, m.Amount)), viaMcp.Select(m => (m.EntryId, m.Type, m.Amount)));
        Assert.Equal(2, viaMcp.Count);
    }

    [Fact]
    public async Task Tools_AsOtherUser_SeeNoneOfTheirData()
    {
        var (_, chartA, b, _) = await ArrangeAsync();
        using var mcp = new McpSession(api, b.Id);

        var statement = Read<IncomeStatementDto>(await mcp.Reports.GetIncomeStatement(2026, 3));
        var sheet = Read<BalanceSheetDto>(await mcp.Reports.GetBalanceSheet(2026));
        var trend = Read<List<MonthlyAmountDto>>(await mcp.Reports.GetExpenseTrend(2026, 3, 1, chartA.Groceries.Id));
        var movements = await mcp.Reports.GetAccountMovements(chartA.Cash.Id, 2026, 3);

        Assert.Equal(0m, statement.TotalIncome);
        Assert.Equal(0m, statement.TotalExpenses);
        Assert.Equal(0m, sheet.TotalAssets);
        Assert.Equal(0m, Assert.Single(trend).Amount);
        if (movements is not string)
            Assert.Empty(Read<List<AccountMovementDto>>(movements));
    }

    [Theory]
    [InlineData(2026, 13)]
    [InlineData(2026, 0)]
    [InlineData(1999, 1)]
    [InlineData(2101, 1)]
    public async Task Tools_InvalidPeriod_ReturnValidationError(int year, int month)
    {
        var user = await api.CreateUserAsync();
        using var mcp = new McpSession(api, user.Id);

        Assert.StartsWith("Validation error:", Assert.IsType<string>(await mcp.Reports.GetIncomeStatement(year, month)));
        Assert.StartsWith("Validation error:", Assert.IsType<string>(await mcp.Reports.GetExpenseTrend(year, month)));
        Assert.StartsWith("Validation error:", Assert.IsType<string>(await mcp.Reports.GetAccountMovements(Guid.NewGuid(), year, month)));
    }

    [Theory]
    [InlineData(1999)]
    [InlineData(2101)]
    public async Task GetBalanceSheet_InvalidYear_ReturnsValidationError(int year)
    {
        var user = await api.CreateUserAsync();
        using var mcp = new McpSession(api, user.Id);

        Assert.StartsWith("Validation error:", Assert.IsType<string>(await mcp.Reports.GetBalanceSheet(year)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(37)]
    public async Task GetExpenseTrend_MonthsOutOfRange_RejectedByBothRestAndMcp(int months)
    {
        var user = await api.CreateUserAsync();
        using var mcp = new McpSession(api, user.Id);

        var viaMcp = await mcp.Reports.GetExpenseTrend(2026, 3, months);
        var viaRest = await user.Client.GetAsync($"/api/report/expense-trend?year=2026&month=3&months={months}");

        Assert.StartsWith("Validation error:", Assert.IsType<string>(viaMcp));
        Assert.Equal(HttpStatusCode.BadRequest, viaRest.StatusCode);
    }

    [Fact]
    public async Task Tools_WithoutPeriod_DefaultToCurrentMonth()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(InCurrentMonth(), Dr(chart.Groceries.Id, 12), Cr(chart.Cash.Id, 12));
        using var mcp = new McpSession(api, user.Id);

        var statement = Read<IncomeStatementDto>(await mcp.Reports.GetIncomeStatement());
        var trend = Read<List<MonthlyAmountDto>>(await mcp.Reports.GetExpenseTrend());

        Assert.Equal(DateTime.UtcNow.Year, statement.Year);
        Assert.Equal(DateTime.UtcNow.Month, statement.Month);
        Assert.Equal(12m, statement.TotalExpenses);
        Assert.Equal(12, trend.Count);
        Assert.Equal(12m, trend[^1].Amount);
    }
}
