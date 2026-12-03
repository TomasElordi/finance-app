using api.Infrastructure;
using System.Net;
using api.DTOs;
using api.Models.Enums;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static api.Tests.Integration.Accounting.AccountingApi;

namespace api.Tests.Integration.Accounting;

[Collection(ApiCollection.Name)]
public class CloseMonthTests(ApiFactory api)
{
    private const string RetainedEarnings = "Resultados Anteriores";

    private static Task<HttpResponseMessage> CloseAsync(TestUser user) =>
        user.Client.PostAsync("/api/entry/close-month", null);

    private static DateTime LastDayOfPreviousMonth()
    {
        var (year, month) = ArgentinaTime.CurrentPeriod(TimeProvider.System);
        var first = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc);
        return first.AddDays(-1);
    }

    [Fact]
    public async Task CloseMonth_NoMovements_Returns400()
    {
        var user = await api.CreateUserAsync();
        await user.CreateChartAsync();

        var response = await CloseAsync(user);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain(await user.GetAccountsAsync(), a => a.Name == RetainedEarnings);
    }

    [Fact]
    public async Task CloseMonth_OnlyBalanceSheetMovements_Returns400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(InPreviousMonth(), Dr(chart.Cash.Id, 500), Cr(chart.Capital.Id, 500));

        var response = await CloseAsync(user);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CloseMonth_Profit_MovesNetResultToRetainedEarningsAsCredit()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(InPreviousMonth(1), Dr(chart.Cash.Id, 1000), Cr(chart.Salary.Id, 1000));
        await user.CreateEntryAsync(InPreviousMonth(5), Dr(chart.Groceries.Id, 300), Cr(chart.Cash.Id, 300));
        await user.CreateEntryAsync(InPreviousMonth(6), Dr(chart.Transport.Id, 50), Cr(chart.Card.Id, 50));

        var response = await CloseAsync(user);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var closing = await response.ReadData<EntryResponseDto>();
        Assert.Equal(LastDayOfPreviousMonth(), closing.Date.ToUniversalTime());
        Assert.Contains(LastDayOfPreviousMonth().ToString("MM/yyyy"), closing.Title);

        var accounts = await user.GetAccountsAsync();
        var retained = Assert.Single(accounts, a => a.Name == RetainedEarnings);
        Assert.Equal(NatureType.Equity, retained.Nature);

        Assert.Equal(4, closing.EntryLines.Count);
        Assert.Contains(closing.EntryLines, l => l.AccountId == chart.Salary.Id && l.Type == EntryLineType.Debit && l.Amount == 1000);
        Assert.Contains(closing.EntryLines, l => l.AccountId == chart.Groceries.Id && l.Type == EntryLineType.Credit && l.Amount == 300);
        Assert.Contains(closing.EntryLines, l => l.AccountId == chart.Transport.Id && l.Type == EntryLineType.Credit && l.Amount == 50);
        Assert.Contains(closing.EntryLines, l => l.AccountId == retained.Id && l.Type == EntryLineType.Credit && l.Amount == 650);
        Assert.Equal(
            closing.EntryLines.Where(l => l.Type == EntryLineType.Debit).Sum(l => l.Amount),
            closing.EntryLines.Where(l => l.Type == EntryLineType.Credit).Sum(l => l.Amount));

        var balances = accounts.ToDictionary(a => a.Id, a => a.Balance);
        Assert.Equal(0m, balances[chart.Salary.Id]);
        Assert.Equal(0m, balances[chart.Groceries.Id]);
        Assert.Equal(0m, balances[chart.Transport.Id]);
        Assert.Equal(650m, balances[retained.Id]);
        Assert.Equal(700m, balances[chart.Cash.Id]);
        Assert.Equal(50m, balances[chart.Card.Id]);
        await EntryTests.AssertStoredBalancesMatchLinesAsync(api, user);

        await using var db = api.CreateDbContext();
        Assert.True((await db.Entries.SingleAsync(e => e.Id == closing.Id)).IsClosing);
    }

    [Fact]
    public async Task CloseMonth_Loss_DebitsRetainedEarnings()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(InPreviousMonth(1), Dr(chart.Cash.Id, 100), Cr(chart.Salary.Id, 100));
        await user.CreateEntryAsync(InPreviousMonth(2), Dr(chart.Groceries.Id, 400), Cr(chart.Card.Id, 400));

        var closing = await (await CloseAsync(user)).ReadData<EntryResponseDto>();

        var retained = Assert.Single(await user.GetAccountsAsync(), a => a.Name == RetainedEarnings);
        Assert.Contains(closing.EntryLines, l => l.AccountId == retained.Id && l.Type == EntryLineType.Debit && l.Amount == 300);
        Assert.Equal(-300m, await user.BalanceOfAsync(retained.Id));
    }

    [Fact]
    public async Task CloseMonth_IncomeEqualsExpenses_ClosesWithoutRetainedEarningsLine()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(InPreviousMonth(1), Dr(chart.Cash.Id, 200), Cr(chart.Salary.Id, 200));
        await user.CreateEntryAsync(InPreviousMonth(2), Dr(chart.Groceries.Id, 200), Cr(chart.Cash.Id, 200));

        var closing = await (await CloseAsync(user)).ReadData<EntryResponseDto>();

        Assert.Equal(2, closing.EntryLines.Count);
        Assert.DoesNotContain(await user.GetAccountsAsync(), a => a.Name == RetainedEarnings);
        Assert.Equal(0m, await user.BalanceOfAsync(chart.Salary.Id));
        Assert.Equal(0m, await user.BalanceOfAsync(chart.Groceries.Id));
    }

    [Fact]
    public async Task CloseMonth_ExistingRetainedEarningsAccount_IsReused()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var existing = await user.CreateAccountAsync(RetainedEarnings, NatureType.Equity);
        await user.CreateEntryAsync(InPreviousMonth(), Dr(chart.Cash.Id, 100), Cr(chart.Salary.Id, 100));

        var closing = await (await CloseAsync(user)).ReadData<EntryResponseDto>();

        Assert.Single(await user.GetAccountsAsync(), a => a.Name == RetainedEarnings);
        Assert.Contains(closing.EntryLines, l => l.AccountId == existing.Id && l.Amount == 100);
        Assert.Equal(100m, await user.BalanceOfAsync(existing.Id));
    }

    [Fact]
    public async Task CloseMonth_Twice_SecondReturns400AndChangesNothing()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(InPreviousMonth(), Dr(chart.Cash.Id, 100), Cr(chart.Salary.Id, 100));
        Assert.Equal(HttpStatusCode.Created, (await CloseAsync(user)).StatusCode);
        var before = await user.GetAccountsAsync();

        var response = await CloseAsync(user);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(before.Select(a => (a.Id, a.Balance)).OrderBy(x => x.Id),
            (await user.GetAccountsAsync()).Select(a => (a.Id, a.Balance)).OrderBy(x => x.Id));
        await using var db = api.CreateDbContext();
        Assert.Equal(1, await db.Entries.CountAsync(e => e.UserId == user.Id && e.IsClosing));
    }

    // Several rounds widen the window in which two requests could both pass the
    // "already closed" check; one round alone only caught the race now and then.
    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    public async Task CloseMonth_ConcurrentRequests_CloseOnlyOnce(int concurrency)
    {
        for (var round = 0; round < 5; round++)
        {
            var user = await api.CreateUserAsync();
            var chart = await user.CreateChartAsync();
            await user.CreateEntryAsync(InPreviousMonth(), Dr(chart.Cash.Id, 100), Cr(chart.Salary.Id, 100));

            var responses = await Task.WhenAll(Enumerable.Range(0, concurrency).Select(_ => CloseAsync(user)));

            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
            Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.Created),
                r => Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode));
            await using var db = api.CreateDbContext();
            Assert.Equal(1, await db.Entries.CountAsync(e => e.UserId == user.Id && e.IsClosing));
            Assert.Equal(0m, await user.BalanceOfAsync(chart.Salary.Id));
            await EntryTests.AssertStoredBalancesMatchLinesAsync(api, user);
        }
    }

    [Fact]
    public async Task CloseMonth_ConcurrentRequestsFromDifferentUsers_EachClosesOwnMonth()
    {
        var users = new List<(TestUser User, Guid SalaryId)>();
        for (var i = 0; i < 4; i++)
        {
            var user = await api.CreateUserAsync();
            var chart = await user.CreateChartAsync();
            await user.CreateEntryAsync(InPreviousMonth(), Dr(chart.Cash.Id, 100 + i), Cr(chart.Salary.Id, 100 + i));
            users.Add((user, chart.Salary.Id));
        }

        var responses = await Task.WhenAll(users.Select(u => CloseAsync(u.User)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        await using var db = api.CreateDbContext();
        for (var i = 0; i < users.Count; i++)
        {
            var (user, salaryId) = users[i];
            var closing = await db.Entries.Include(e => e.EntryLines)
                .SingleAsync(e => e.UserId == user.Id && e.IsClosing);
            Assert.Contains(closing.EntryLines, l => l.AccountId == salaryId && l.Amount == 100 + i);
            Assert.Equal(0m, await user.BalanceOfAsync(salaryId));
        }
    }

    [Fact]
    public async Task CloseMonth_MovementsInCurrentMonth_AreNotClosed()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(InPreviousMonth(), Dr(chart.Cash.Id, 100), Cr(chart.Salary.Id, 100));
        await user.CreateEntryAsync(InCurrentMonth(), Dr(chart.Cash.Id, 40), Cr(chart.Salary.Id, 40));

        var closing = await (await CloseAsync(user)).ReadData<EntryResponseDto>();

        Assert.Contains(closing.EntryLines, l => l.AccountId == chart.Salary.Id && l.Amount == 100);
        Assert.Equal(40m, await user.BalanceOfAsync(chart.Salary.Id));
    }

    [Fact]
    public async Task CloseMonth_OnlyCurrentMonthMovements_Returns400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(InCurrentMonth(), Dr(chart.Cash.Id, 40), Cr(chart.Salary.Id, 40));

        var response = await CloseAsync(user);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CloseMonth_IncludesUnclosedOlderMonths()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(InPreviousMonth().AddMonths(-3), Dr(chart.Cash.Id, 70), Cr(chart.Salary.Id, 70));
        await user.CreateEntryAsync(InPreviousMonth(), Dr(chart.Cash.Id, 30), Cr(chart.Salary.Id, 30));

        var closing = await (await CloseAsync(user)).ReadData<EntryResponseDto>();

        Assert.Contains(closing.EntryLines, l => l.AccountId == chart.Salary.Id && l.Amount == 100);
        Assert.Equal(0m, await user.BalanceOfAsync(chart.Salary.Id));
    }

    [Fact]
    public async Task CloseMonth_DoesNotTouchOtherUsers()
    {
        var a = await api.CreateUserAsync();
        var b = await api.CreateUserAsync();
        var chartA = await a.CreateChartAsync();
        var chartB = await b.CreateChartAsync();
        await a.CreateEntryAsync(InPreviousMonth(), Dr(chartA.Cash.Id, 100), Cr(chartA.Salary.Id, 100));
        await b.CreateEntryAsync(InPreviousMonth(), Dr(chartB.Cash.Id, 999), Cr(chartB.Salary.Id, 999));

        var closing = await (await CloseAsync(a)).ReadData<EntryResponseDto>();

        Assert.DoesNotContain(closing.EntryLines, l => l.AccountId == chartB.Salary.Id);
        Assert.Equal(999m, await b.BalanceOfAsync(chartB.Salary.Id));
        Assert.DoesNotContain(await b.GetAccountsAsync(), x => x.Name == RetainedEarnings);
        // B can still close their own month.
        Assert.Equal(HttpStatusCode.Created, (await CloseAsync(b)).StatusCode);
    }

    [Fact]
    public async Task CloseMonth_ThenDeleteClosingEntry_RestoresResultBalancesAndAllowsClosingAgain()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(InPreviousMonth(), Dr(chart.Cash.Id, 100), Cr(chart.Salary.Id, 100));
        var closing = await (await CloseAsync(user)).ReadData<EntryResponseDto>();

        Assert.Equal(HttpStatusCode.NoContent, (await user.Client.DeleteAsync($"/api/entry/{closing.Id}")).StatusCode);

        Assert.Equal(100m, await user.BalanceOfAsync(chart.Salary.Id));
        Assert.Equal(HttpStatusCode.Created, (await CloseAsync(user)).StatusCode);
        Assert.Equal(0m, await user.BalanceOfAsync(chart.Salary.Id));
    }
}
