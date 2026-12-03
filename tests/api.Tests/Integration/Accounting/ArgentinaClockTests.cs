using System.Net;
using api.DTOs;
using api.Mcp;
using api.Services;
using api.Tests.Integration.Cards;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.Accounting.AccountingApi;
using static api.Tests.Integration.SharedExpenses.SharedApi;

namespace api.Tests.Integration.Accounting;

// "Today" and "this month" are Argentina's (UTC-3), not UTC's: from 21:00 on the last day of
// a month, UTC is already in the next one. The clock is pinned around the end of November 2026.
[Collection(ApiCollection.Name)]
public class ArgentinaClockTests(ApiFactory api)
{
    private static readonly DateTimeOffset At2100OnNov30 = new(2026, 11, 30, 21, 0, 0, TimeSpan.FromHours(-3));
    private static readonly DateTimeOffset At2359OnNov30 = new(2026, 11, 30, 23, 59, 0, TimeSpan.FromHours(-3));
    private static readonly DateTimeOffset At0000OnDec1 = new(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(-3));

    // A user with income in October and in November 2026.
    private async Task<(TestUser User, Chart Chart)> UserWithOctoberAndNovemberAsync()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(Utc(2026, 10, 15), Dr(chart.Cash.Id, 100), Cr(chart.Salary.Id, 100));
        await user.CreateEntryAsync(Utc(2026, 11, 15), Dr(chart.Cash.Id, 40), Cr(chart.Salary.Id, 40));
        return (user, chart);
    }

    [Theory]
    [MemberData(nameof(StillNovember))]
    public async Task CloseMonth_LateOnLastDayInArgentina_ClosesOctober(DateTimeOffset now)
    {
        var (user, chart) = await UserWithOctoberAndNovemberAsync();
        await using var app = api.At(now);

        var response = await app.ClientFor(user).PostAsync("/api/entry/close-month", null);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var closing = await response.ReadData<EntryResponseDto>();
        Assert.Equal(new DateTime(2026, 10, 31, 0, 0, 0, DateTimeKind.Utc), closing.Date.ToUniversalTime());
        Assert.Contains("10/2026", closing.Title);
        // November's income is still open.
        Assert.Equal(40m, await user.BalanceOfAsync(chart.Salary.Id));
    }

    public static TheoryData<DateTimeOffset> StillNovember => [At2100OnNov30, At2359OnNov30];

    [Fact]
    public async Task CloseMonth_AtMidnightInArgentina_ClosesNovember()
    {
        var (user, chart) = await UserWithOctoberAndNovemberAsync();
        await using var app = api.At(At0000OnDec1);

        var response = await app.ClientFor(user).PostAsync("/api/entry/close-month", null);

        var closing = await response.ReadData<EntryResponseDto>();
        Assert.Equal(new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc), closing.Date.ToUniversalTime());
        Assert.Equal(0m, await user.BalanceOfAsync(chart.Salary.Id));
    }

    [Fact]
    public async Task CloseMonth_ViaMcpAt2100_ClosesOctoberLikeRest()
    {
        var (user, _) = await UserWithOctoberAndNovemberAsync();
        await using var app = api.At(At2100OnNov30);
        using var mcp = new McpSession(app, user.Id);

        var result = await mcp.Entries.CloseMonth();

        Assert.StartsWith("Created closing entry", result);
        Assert.Contains("2026-10-31", result);
    }

    // ---- MCP defaults ----

    [Fact]
    public async Task ReportDefaults_At2100_UseNovember()
    {
        var (user, chart) = await UserWithOctoberAndNovemberAsync();
        using var mcp = new McpSession(api, user.Id, new FixedClock(At2100OnNov30));

        var movements = Assert.IsAssignableFrom<IEnumerable<AccountMovementDto>>(await mcp.Reports.GetAccountMovements(chart.Salary.Id));

        Assert.Equal(40m, Assert.Single(movements).Amount);
    }

    [Fact]
    public async Task CardStatementDefault_At2359_IsNovemberAndAtMidnightDecember()
    {
        var user = await api.CreateUserAsync();
        using var scope = new McpToolScope(api, user.Id);

        var late = Assert.IsType<CardStatementDto>(await new CardTools(scope.Service<ICardService>(), scope.Accessor, new FixedClock(At2359OnNov30)).GetCardStatement());
        var midnight = Assert.IsType<CardStatementDto>(await new CardTools(scope.Service<ICardService>(), scope.Accessor, new FixedClock(At0000OnDec1)).GetCardStatement());

        Assert.Equal((2026, 11), (late.Year, late.Month));
        Assert.Equal((2026, 12), (midnight.Year, midnight.Month));
    }

    [Fact]
    public async Task SharedExpenseWithoutDate_At2100_IsDatedNov30()
    {
        var (group, users) = await GroupWith(api, 1);
        using var scope = new McpToolScope(api, users[0].Id);
        var tools = new SharedExpenseTools(scope.Service<ISharedGroupService>(), scope.Accessor, new FixedClock(At2100OnNov30));

        var expense = Assert.IsType<SharedExpenseDto>(await tools.CreateSharedExpense(group.Id, "Super", 100m, users[0].Id));

        Assert.Equal(new DateOnly(2026, 11, 30), expense.Date);
    }
}
