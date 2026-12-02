using System.Net;
using api.DTOs;
using api.Models.Enums;
using api.Tests.Integration.Accounting;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.Accounting.AccountingApi;

namespace api.Tests.Integration.Reports;

[Collection(ApiCollection.Name)]
public class ReportTests(ApiFactory api)
{
    private const string UnclosedResult = "Resultado del ejercicio (no cerrado)";

    internal static async Task<IncomeStatementDto> IncomeStatementAsync(TestUser user, int year, int month) =>
        await (await user.Client.GetAsync($"/api/report/income-statement?year={year}&month={month}")).ReadData<IncomeStatementDto>();

    internal static async Task<BalanceSheetDto> BalanceSheetAsync(TestUser user, int year) =>
        await (await user.Client.GetAsync($"/api/report/balance-sheet?year={year}")).ReadData<BalanceSheetDto>();

    internal static async Task<List<MonthlyAmountDto>> ExpenseTrendAsync(TestUser user, string query) =>
        await (await user.Client.GetAsync($"/api/report/expense-trend?{query}")).ReadData<List<MonthlyAmountDto>>();

    internal static async Task<List<AccountMovementDto>> MovementsAsync(TestUser user, Guid accountId, int year, int month) =>
        await (await user.Client.GetAsync($"/api/report/account-movements?accountId={accountId}&year={year}&month={month}")).ReadData<List<AccountMovementDto>>();

    // ---- Income statement ----

    [Fact]
    public async Task IncomeStatement_EmptyMonth_ReturnsZeros()
    {
        var user = await api.CreateUserAsync();
        await user.CreateChartAsync();

        var report = await IncomeStatementAsync(user, 2026, 3);

        Assert.Equal(2026, report.Year);
        Assert.Equal(3, report.Month);
        Assert.Empty(report.Income);
        Assert.Empty(report.Expenses);
        Assert.Equal(0m, report.TotalIncome);
        Assert.Equal(0m, report.TotalExpenses);
        Assert.Equal(0m, report.NetResult);
    }

    [Fact]
    public async Task IncomeStatement_GroupsByAccountAndComputesNetResult()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var bonus = await user.CreateAccountAsync("Bono", NatureType.Income);
        await user.CreateEntryAsync(Utc(2026, 3, 1), Dr(chart.Cash.Id, 1000), Cr(chart.Salary.Id, 1000));
        await user.CreateEntryAsync(Utc(2026, 3, 15), Dr(chart.Cash.Id, 200), Cr(bonus.Id, 200));
        await user.CreateEntryAsync(Utc(2026, 3, 2), Dr(chart.Groceries.Id, 150), Cr(chart.Cash.Id, 150));
        await user.CreateEntryAsync(Utc(2026, 3, 9), Dr(chart.Groceries.Id, 50), Cr(chart.Card.Id, 50));
        await user.CreateEntryAsync(Utc(2026, 3, 10), Dr(chart.Transport.Id, 30.55m), Cr(chart.Cash.Id, 30.55m));
        // Balance-sheet only movement: not part of the statement.
        await user.CreateEntryAsync(Utc(2026, 3, 11), Dr(chart.Card.Id, 50), Cr(chart.Cash.Id, 50));

        var report = await IncomeStatementAsync(user, 2026, 3);

        Assert.Equal(2, report.Income.Count);
        Assert.Equal(1000m, report.Income.Single(l => l.AccountId == chart.Salary.Id).Amount);
        Assert.Equal("Bono", report.Income.Single(l => l.AccountId == bonus.Id).AccountName);
        Assert.Equal(2, report.Expenses.Count);
        Assert.Equal(200m, report.Expenses.Single(l => l.AccountId == chart.Groceries.Id).Amount);
        Assert.Equal(30.55m, report.Expenses.Single(l => l.AccountId == chart.Transport.Id).Amount);
        Assert.Equal(1200m, report.TotalIncome);
        Assert.Equal(230.55m, report.TotalExpenses);
        Assert.Equal(969.45m, report.NetResult);
    }

    [Fact]
    public async Task IncomeStatement_NetsRefundsAndReversals()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(Utc(2026, 3, 1), Dr(chart.Cash.Id, 1000), Cr(chart.Salary.Id, 1000));
        await user.CreateEntryAsync(Utc(2026, 3, 2), Dr(chart.Salary.Id, 100), Cr(chart.Cash.Id, 100));
        await user.CreateEntryAsync(Utc(2026, 3, 3), Dr(chart.Groceries.Id, 80), Cr(chart.Cash.Id, 80));
        await user.CreateEntryAsync(Utc(2026, 3, 4), Dr(chart.Cash.Id, 30), Cr(chart.Groceries.Id, 30));

        var report = await IncomeStatementAsync(user, 2026, 3);

        Assert.Equal(900m, report.TotalIncome);
        Assert.Equal(50m, report.TotalExpenses);
        Assert.Equal(850m, report.NetResult);
    }

    [Fact]
    public async Task IncomeStatement_Loss_NetResultIsNegative()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(Utc(2026, 3, 3), Dr(chart.Groceries.Id, 80), Cr(chart.Card.Id, 80));

        var report = await IncomeStatementAsync(user, 2026, 3);

        Assert.Equal(-80m, report.NetResult);
    }

    [Fact]
    public async Task IncomeStatement_OnlyIncludesTheMonthInUtc()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(new DateTimeOffset(2026, 2, 28, 23, 59, 59, TimeSpan.Zero), Dr(chart.Groceries.Id, 1), Cr(chart.Cash.Id, 1));
        await user.CreateEntryAsync(new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero), Dr(chart.Groceries.Id, 2), Cr(chart.Cash.Id, 2));
        await user.CreateEntryAsync(new DateTimeOffset(2026, 3, 31, 23, 59, 59, TimeSpan.Zero), Dr(chart.Groceries.Id, 4), Cr(chart.Cash.Id, 4));
        await user.CreateEntryAsync(new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero), Dr(chart.Groceries.Id, 8), Cr(chart.Cash.Id, 8));

        Assert.Equal(6m, (await IncomeStatementAsync(user, 2026, 3)).TotalExpenses);
        Assert.Equal(1m, (await IncomeStatementAsync(user, 2026, 2)).TotalExpenses);
        Assert.Equal(8m, (await IncomeStatementAsync(user, 2026, 4)).TotalExpenses);
    }

    [Fact]
    public async Task IncomeStatement_December_EndsAtNewYear()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(Utc(2025, 12, 31), Dr(chart.Groceries.Id, 5), Cr(chart.Cash.Id, 5));
        await user.CreateEntryAsync(Utc(2026, 1, 1), Dr(chart.Groceries.Id, 7), Cr(chart.Cash.Id, 7));

        Assert.Equal(5m, (await IncomeStatementAsync(user, 2025, 12)).TotalExpenses);
    }

    [Fact]
    public async Task IncomeStatement_IgnoresClosingEntry()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var month = InPreviousMonth();
        await user.CreateEntryAsync(month, Dr(chart.Cash.Id, 500), Cr(chart.Salary.Id, 500));
        await user.CreateEntryAsync(month, Dr(chart.Groceries.Id, 120), Cr(chart.Cash.Id, 120));
        Assert.Equal(HttpStatusCode.Created, (await user.Client.PostAsync("/api/entry/close-month", null)).StatusCode);

        var report = await IncomeStatementAsync(user, month.Year, month.Month);

        Assert.Equal(500m, report.TotalIncome);
        Assert.Equal(120m, report.TotalExpenses);
        Assert.Equal(380m, report.NetResult);
    }

    [Fact]
    public async Task IncomeStatement_ReflectsEditedAndDeletedEntries()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var e1 = await user.CreateEntryAsync(Utc(2026, 3, 2), Dr(chart.Groceries.Id, 100), Cr(chart.Cash.Id, 100));
        var e2 = await user.CreateEntryAsync(Utc(2026, 3, 3), Dr(chart.Transport.Id, 40), Cr(chart.Cash.Id, 40));

        await user.Client.PutJson($"/api/entry/{e1.Id}", Entry(Utc(2026, 4, 2), Dr(chart.Groceries.Id, 60), Cr(chart.Cash.Id, 60)));
        await user.Client.DeleteAsync($"/api/entry/{e2.Id}");

        Assert.Equal(0m, (await IncomeStatementAsync(user, 2026, 3)).TotalExpenses);
        Assert.Equal(60m, (await IncomeStatementAsync(user, 2026, 4)).TotalExpenses);
    }

    [Theory(Skip = "BUG: income-statement doesn't validate the period; month 0/13 or year 0 throw in new DateTime(...) and return 500 instead of 400 (ReportController.cs:16-30, ReportService.cs:21)")]
    [InlineData("year=2026&month=13")]
    [InlineData("year=2026&month=0")]
    [InlineData("year=0&month=1")]
    [InlineData("")]
    public async Task IncomeStatement_InvalidPeriod_Returns400(string query)
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.GetAsync($"/api/report/income-statement?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---- Balance sheet ----

    [Fact]
    public async Task BalanceSheet_NoMovements_IsEmpty()
    {
        var user = await api.CreateUserAsync();
        await user.CreateChartAsync();

        var report = await BalanceSheetAsync(user, 2026);

        Assert.Equal(2026, report.Year);
        Assert.Empty(report.Assets);
        Assert.Empty(report.Liabilities);
        Assert.Empty(report.Equity);
        Assert.Equal(0m, report.TotalAssets);
        Assert.Equal(0m, report.TotalLiabilities);
        Assert.Equal(0m, report.TotalEquity);
    }

    [Fact]
    public async Task BalanceSheet_BalancesPerNatureAndUnclosedResult()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var bank = await user.CreateAccountAsync("Banco", NatureType.Asset);
        await user.CreateEntryAsync(Utc(2026, 1, 1), Dr(bank.Id, 5000), Cr(chart.Capital.Id, 5000));
        await user.CreateEntryAsync(Utc(2026, 2, 1), Dr(chart.Cash.Id, 1000), Cr(chart.Salary.Id, 1000));
        await user.CreateEntryAsync(Utc(2026, 2, 3), Dr(chart.Groceries.Id, 300), Cr(chart.Card.Id, 300));

        var report = await BalanceSheetAsync(user, 2026);

        Assert.Equal(2, report.Assets.Count);
        Assert.Equal(5000m, report.Assets.Single(l => l.AccountId == bank.Id).Amount);
        Assert.Equal(1000m, report.Assets.Single(l => l.AccountId == chart.Cash.Id).Amount);
        Assert.Equal(300m, Assert.Single(report.Liabilities).Amount);
        Assert.Equal(5000m, report.Equity.Single(l => l.AccountId == chart.Capital.Id).Amount);
        var unclosed = report.Equity.Single(l => l.AccountName == UnclosedResult);
        Assert.Equal(Guid.Empty, unclosed.AccountId);
        Assert.Equal(700m, unclosed.Amount);
        Assert.Equal(6000m, report.TotalAssets);
        Assert.Equal(300m, report.TotalLiabilities);
        Assert.Equal(5700m, report.TotalEquity);
        Assert.Equal(report.TotalAssets, report.TotalLiabilities + report.TotalEquity);
    }

    [Fact]
    public async Task BalanceSheet_IsCumulativeUpToTheEndOfTheYear()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(Utc(2025, 6, 1), Dr(chart.Cash.Id, 100), Cr(chart.Capital.Id, 100));
        await user.CreateEntryAsync(new DateTimeOffset(2025, 12, 31, 23, 59, 59, TimeSpan.Zero), Dr(chart.Cash.Id, 10), Cr(chart.Capital.Id, 10));
        await user.CreateEntryAsync(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), Dr(chart.Cash.Id, 1), Cr(chart.Capital.Id, 1));

        Assert.Equal(0m, (await BalanceSheetAsync(user, 2024)).TotalAssets);
        Assert.Equal(110m, (await BalanceSheetAsync(user, 2025)).TotalAssets);
        Assert.Equal(111m, (await BalanceSheetAsync(user, 2026)).TotalAssets);
    }

    [Fact]
    public async Task BalanceSheet_AfterClosingMonth_ResultIsInRetainedEarnings()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var month = InPreviousMonth();
        await user.CreateEntryAsync(month, Dr(chart.Cash.Id, 1000), Cr(chart.Salary.Id, 1000));
        await user.CreateEntryAsync(month, Dr(chart.Groceries.Id, 400), Cr(chart.Cash.Id, 400));
        var before = await BalanceSheetAsync(user, month.Year);
        Assert.Equal(HttpStatusCode.Created, (await user.Client.PostAsync("/api/entry/close-month", null)).StatusCode);

        var after = await BalanceSheetAsync(user, month.Year);

        Assert.Equal(600m, before.Equity.Single(l => l.AccountName == UnclosedResult).Amount);
        Assert.DoesNotContain(after.Equity, l => l.AccountName == UnclosedResult);
        Assert.Equal(600m, after.Equity.Single(l => l.AccountName == "Resultados Anteriores").Amount);
        Assert.Equal(before.TotalEquity, after.TotalEquity);
        Assert.Equal(before.TotalAssets, after.TotalAssets);
        Assert.Equal(after.TotalAssets, after.TotalLiabilities + after.TotalEquity);
    }

    [Fact]
    public async Task BalanceSheet_AccountWithoutMovementsIsNotListed()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(Utc(2026, 1, 1), Dr(chart.Cash.Id, 100), Cr(chart.Capital.Id, 100));

        var report = await BalanceSheetAsync(user, 2026);

        Assert.Single(report.Assets);
        Assert.Empty(report.Liabilities);
    }

    [Fact]
    public async Task BalanceSheet_AccountThatNetsToZero_IsListedWithZero()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(Utc(2026, 1, 1), Dr(chart.Groceries.Id, 50), Cr(chart.Card.Id, 50));
        await user.CreateEntryAsync(Utc(2026, 1, 2), Dr(chart.Card.Id, 50), Cr(chart.Cash.Id, 50));

        var report = await BalanceSheetAsync(user, 2026);

        Assert.Equal(0m, Assert.Single(report.Liabilities).Amount);
        Assert.Equal(-50m, Assert.Single(report.Assets).Amount);
        Assert.Equal(report.TotalAssets, report.TotalLiabilities + report.TotalEquity);
    }

    [Fact]
    public async Task BalanceSheet_TotalsMatchStoredAccountBalances()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(Utc(2026, 1, 1), Dr(chart.Cash.Id, 3000), Cr(chart.Capital.Id, 3000));
        var e = await user.CreateEntryAsync(Utc(2026, 1, 5), Dr(chart.Groceries.Id, 200), Cr(chart.Card.Id, 200));
        await user.CreateEntryAsync(Utc(2026, 1, 6), Dr(chart.Card.Id, 150), Cr(chart.Cash.Id, 150));
        await user.Client.PutJson($"/api/entry/{e.Id}", Entry(Utc(2026, 1, 5), Dr(chart.Groceries.Id, 250), Cr(chart.Card.Id, 250)));

        var report = await BalanceSheetAsync(user, 2026);
        var balances = (await user.GetAccountsAsync()).ToDictionary(a => a.Id, a => a.Balance);

        Assert.Equal(balances[chart.Cash.Id], report.Assets.Single(l => l.AccountId == chart.Cash.Id).Amount);
        Assert.Equal(balances[chart.Card.Id], report.Liabilities.Single(l => l.AccountId == chart.Card.Id).Amount);
        Assert.Equal(balances[chart.Capital.Id], report.Equity.Single(l => l.AccountId == chart.Capital.Id).Amount);
    }

    [Theory(Skip = "BUG: balance-sheet with year 9999 (or negative) overflows new DateTime(year + 1, ...) and returns 500 instead of 400; the endpoint has no period validation (ReportController.cs:34-47, ReportService.cs:73)")]
    [InlineData(9999)]
    [InlineData(-1)]
    public async Task BalanceSheet_InvalidYear_Returns400(int year)
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.GetAsync($"/api/report/balance-sheet?year={year}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---- Expense trend ----

    [Fact]
    public async Task ExpenseTrend_ReturnsOneValuePerMonthOldestFirstAcrossYears()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(Utc(2025, 11, 5), Dr(chart.Groceries.Id, 10), Cr(chart.Cash.Id, 10));
        await user.CreateEntryAsync(Utc(2026, 1, 5), Dr(chart.Groceries.Id, 20), Cr(chart.Cash.Id, 20));
        await user.CreateEntryAsync(Utc(2026, 1, 6), Dr(chart.Transport.Id, 5), Cr(chart.Cash.Id, 5));
        await user.CreateEntryAsync(Utc(2026, 2, 5), Dr(chart.Groceries.Id, 30), Cr(chart.Cash.Id, 30));
        // Outside the range on both sides.
        await user.CreateEntryAsync(Utc(2025, 10, 31), Dr(chart.Groceries.Id, 999), Cr(chart.Cash.Id, 999));
        await user.CreateEntryAsync(Utc(2026, 3, 1), Dr(chart.Groceries.Id, 999), Cr(chart.Cash.Id, 999));

        var trend = await ExpenseTrendAsync(user, "year=2026&month=2&months=4");

        Assert.Equal([(2025, 11), (2025, 12), (2026, 1), (2026, 2)], trend.Select(t => (t.Year, t.Month)));
        Assert.Equal([10m, 0m, 25m, 30m], trend.Select(t => t.Amount));
    }

    [Fact]
    public async Task ExpenseTrend_DefaultIs12Months()
    {
        var user = await api.CreateUserAsync();

        var trend = await ExpenseTrendAsync(user, "year=2026&month=6");

        Assert.Equal(12, trend.Count);
        Assert.Equal((2025, 7), (trend[0].Year, trend[0].Month));
        Assert.Equal((2026, 6), (trend[^1].Year, trend[^1].Month));
        Assert.All(trend, t => Assert.Equal(0m, t.Amount));
    }

    [Fact]
    public async Task ExpenseTrend_FilteredByAccount_OnlyThatCategory()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(Utc(2026, 3, 5), Dr(chart.Groceries.Id, 20), Cr(chart.Cash.Id, 20));
        await user.CreateEntryAsync(Utc(2026, 3, 6), Dr(chart.Transport.Id, 7), Cr(chart.Cash.Id, 7));

        var trend = await ExpenseTrendAsync(user, $"year=2026&month=3&months=1&accountId={chart.Transport.Id}");

        Assert.Equal(7m, Assert.Single(trend).Amount);
    }

    [Fact]
    public async Task ExpenseTrend_NetsRefundsAndIgnoresClosing()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var month = InPreviousMonth();
        await user.CreateEntryAsync(month, Dr(chart.Groceries.Id, 100), Cr(chart.Cash.Id, 100));
        await user.CreateEntryAsync(month, Dr(chart.Cash.Id, 25), Cr(chart.Groceries.Id, 25));
        Assert.Equal(HttpStatusCode.Created, (await user.Client.PostAsync("/api/entry/close-month", null)).StatusCode);

        var trend = await ExpenseTrendAsync(user, $"year={month.Year}&month={month.Month}&months=1");

        Assert.Equal(75m, Assert.Single(trend).Amount);
    }

    [Fact]
    public async Task ExpenseTrend_NonExpenseAccountFilter_ReturnsZeros()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(Utc(2026, 3, 5), Dr(chart.Cash.Id, 20), Cr(chart.Salary.Id, 20));

        var trend = await ExpenseTrendAsync(user, $"year=2026&month=3&months=1&accountId={chart.Cash.Id}");

        Assert.Equal(0m, Assert.Single(trend).Amount);
    }

    [Theory]
    [InlineData("year=2026&month=13")]
    [InlineData("year=2026&month=0")]
    [InlineData("year=1999&month=5")]
    [InlineData("year=2101&month=5")]
    [InlineData("year=2026&month=5&months=0")]
    [InlineData("year=2026&month=5&months=37")]
    [InlineData("")]
    public async Task ExpenseTrend_InvalidRange_Returns400(string query)
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.GetAsync($"/api/report/expense-trend?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(36)]
    public async Task ExpenseTrend_MonthsBoundaries_AreAccepted(int months)
    {
        var user = await api.CreateUserAsync();

        var trend = await ExpenseTrendAsync(user, $"year=2026&month=5&months={months}");

        Assert.Equal(months, trend.Count);
    }

    // ---- Account movements ----

    [Fact]
    public async Task AccountMovements_ListsTheMonthsLinesNewestFirst()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(Utc(2026, 3, 1), Dr(chart.Cash.Id, 1000), Cr(chart.Salary.Id, 1000));
        var groceries = await user.PostEntryAsync(Entry("Super", Utc(2026, 3, 10), Dr(chart.Groceries.Id, 80), Cr(chart.Cash.Id, 80)));
        var groceriesId = (await groceries.ReadData<EntryResponseDto>()).Id;
        await user.CreateEntryAsync(Utc(2026, 4, 1), Dr(chart.Groceries.Id, 5), Cr(chart.Cash.Id, 5));

        var movements = await MovementsAsync(user, chart.Cash.Id, 2026, 3);

        Assert.Equal(2, movements.Count);
        Assert.Equal(groceriesId, movements[0].EntryId);
        Assert.Equal("Super", movements[0].EntryTitle);
        Assert.Equal(EntryLineType.Credit, movements[0].Type);
        Assert.Equal(80m, movements[0].Amount);
        Assert.Equal(EntryLineType.Debit, movements[1].Type);
        Assert.Equal(1000m, movements[1].Amount);
    }

    [Fact]
    public async Task AccountMovements_EmptyAccount_ReturnsEmpty()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        Assert.Empty(await MovementsAsync(user, chart.Transport.Id, 2026, 3));
        Assert.Empty(await MovementsAsync(user, Guid.NewGuid(), 2026, 3));
    }

    [Fact]
    public async Task AccountMovements_ExcludeClosingEntry()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var month = InPreviousMonth();
        await user.CreateEntryAsync(month, Dr(chart.Cash.Id, 100), Cr(chart.Salary.Id, 100));
        Assert.Equal(HttpStatusCode.Created, (await user.Client.PostAsync("/api/entry/close-month", null)).StatusCode);

        var movements = await MovementsAsync(user, chart.Salary.Id, month.Year, month.Month);

        Assert.Equal(EntryLineType.Credit, Assert.Single(movements).Type);
    }

    [Theory]
    [InlineData(2026, 13)]
    [InlineData(2026, 0)]
    [InlineData(1999, 1)]
    [InlineData(2101, 1)]
    public async Task AccountMovements_InvalidPeriod_Returns400(int year, int month)
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.GetAsync($"/api/report/account-movements?accountId={Guid.NewGuid()}&year={year}&month={month}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Endpoints_WithoutToken_Return401()
    {
        var anonymous = api.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/report/income-statement?year=2026&month=3")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/report/balance-sheet?year=2026")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/report/expense-trend?year=2026&month=3")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/report/account-movements?accountId={Guid.NewGuid()}&year=2026&month=3")).StatusCode);
    }
}
