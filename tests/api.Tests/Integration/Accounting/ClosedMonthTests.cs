using System.Net;
using api.DTOs;
using api.Models;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static api.Tests.Integration.Accounting.AccountingApi;
using static api.Tests.Integration.Accounting.McpSession;

namespace api.Tests.Integration.Accounting;

// Closing entries can't be edited, only the latest one can be deleted (which reopens its
// month), and nothing dated in a closed month can be created, edited or deleted. The rules
// live in EntryService, so REST and MCP must answer the same.
[Collection(ApiCollection.Name)]
public class ClosedMonthTests(ApiFactory api)
{
    // First instant of the current month (00:00 UTC of day 1, the date the UI sends):
    // everything before it is in the month close-month closes.
    private static DateTimeOffset FirstOfCurrentMonth() => new(InCurrentMonth().Date, TimeSpan.Zero);

    private sealed record Closed(TestUser User, Chart Chart, EntryResponseDto Closing, EntryResponseDto InClosedMonth);

    // A user whose previous month is closed, with one ordinary entry in it.
    private async Task<Closed> ClosedPreviousMonthAsync()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var entry = await user.CreateEntryAsync(InPreviousMonth(3), Dr(chart.Cash.Id, 100), Cr(chart.Salary.Id, 100));
        var response = await user.Client.PostAsync("/api/entry/close-month", null);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return new Closed(user, chart, await response.ReadData<EntryResponseDto>(), entry);
    }

    private static Task<HttpResponseMessage> PutAsync(TestUser user, Guid id, object body) =>
        user.Client.PutJson($"/api/entry/{id}", body);

    private static async Task<string> ErrorOf(HttpResponseMessage response) =>
        (await response.Content.ReadAsStringAsync());

    // Inserts a closing entry with no lines on the last day of the month `monthsBack`
    // months before the current one, as if the user had closed it back then.
    private async Task<Guid> InsertOlderClosingAsync(TestUser user, int monthsBack)
    {
        var lastDay = FirstOfCurrentMonth().AddMonths(-monthsBack + 1).AddDays(-1).UtcDateTime;
        await using var db = api.CreateDbContext();
        var entry = new Entry { Id = Guid.NewGuid(), UserId = user.Id, Title = "Cierre viejo", Date = lastDay, IsClosing = true };
        db.Entries.Add(entry);
        await db.SaveChangesAsync();
        return entry.Id;
    }

    // ---- IsClosing in the responses ----

    [Fact]
    public async Task Get_ExposesIsClosing()
    {
        var c = await ClosedPreviousMonthAsync();
        Assert.True(c.Closing.IsClosing);
        Assert.False(c.InClosedMonth.IsClosing);

        var list = await (await c.User.Client.GetAsync("/api/entry")).ReadData<GetEntriesResponseDto>();
        Assert.True(list.Entries.Single(e => e.Id == c.Closing.Id).IsClosing);
        Assert.False(list.Entries.Single(e => e.Id == c.InClosedMonth.Id).IsClosing);

        var single = await (await c.User.Client.GetAsync($"/api/entry/{c.Closing.Id}")).ReadData<EntryResponseDto>();
        Assert.True(single.IsClosing);
    }

    // ---- Closing entries ----

    [Fact]
    public async Task Put_ClosingEntry_Returns400AndChangesNothing()
    {
        var c = await ClosedPreviousMonthAsync();
        var before = await c.User.GetAccountsAsync();

        var response = await PutAsync(c.User, c.Closing.Id,
            Entry(InCurrentMonth(), Dr(c.Chart.Cash.Id, 1), Cr(c.Chart.Capital.Id, 1)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("cierre", await ErrorOf(response));
        Assert.Equal(before.Select(a => a.Balance), (await c.User.GetAccountsAsync()).Select(a => a.Balance));
        await using var db = api.CreateDbContext();
        var stored = await db.Entries.Include(e => e.EntryLines).SingleAsync(e => e.Id == c.Closing.Id);
        Assert.Equal(c.Closing.Date, stored.Date);
        Assert.Equal(c.Closing.EntryLines.Count, stored.EntryLines.Count);
    }

    [Fact]
    public async Task Delete_LatestClosing_ReopensTheMonth()
    {
        var c = await ClosedPreviousMonthAsync();

        Assert.Equal(HttpStatusCode.NoContent, (await c.User.Client.DeleteAsync($"/api/entry/{c.Closing.Id}")).StatusCode);

        // The month is open again: its entries can change and it can be closed again.
        Assert.Equal(HttpStatusCode.Created, (await c.User.PostEntryAsync(
            Entry(InPreviousMonth(4), Dr(c.Chart.Groceries.Id, 30), Cr(c.Chart.Cash.Id, 30)))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await c.User.Client.DeleteAsync($"/api/entry/{c.InClosedMonth.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await c.User.Client.PostAsync("/api/entry/close-month", null)).StatusCode);
        await EntryTests.AssertStoredBalancesMatchLinesAsync(api, c.User);
    }

    [Fact]
    public async Task Delete_OlderClosing_Returns400UntilTheLaterOneIsDeleted()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var older = await InsertOlderClosingAsync(user, monthsBack: 2);
        await user.CreateEntryAsync(InPreviousMonth(3), Dr(chart.Cash.Id, 100), Cr(chart.Salary.Id, 100));
        var latest = await (await user.Client.PostAsync("/api/entry/close-month", null)).ReadData<EntryResponseDto>();

        var response = await user.Client.DeleteAsync($"/api/entry/{older}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("último cierre", await ErrorOf(response));
        await using (var db = api.CreateDbContext())
            Assert.True(await db.Entries.AnyAsync(e => e.Id == older));

        Assert.Equal(HttpStatusCode.NoContent, (await user.Client.DeleteAsync($"/api/entry/{latest.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await user.Client.DeleteAsync($"/api/entry/{older}")).StatusCode);
    }

    // ---- Entries in a closed month ----

    [Fact]
    public async Task Post_InClosedMonth_Returns400AndSavesNothing()
    {
        var c = await ClosedPreviousMonthAsync();
        var before = await c.User.GetAccountsAsync();

        var response = await c.User.PostEntryAsync(Entry(InPreviousMonth(20), Dr(c.Chart.Groceries.Id, 50), Cr(c.Chart.Cash.Id, 50)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("ya está cerrado", await ErrorOf(response));
        Assert.Equal(before.Select(a => a.Balance), (await c.User.GetAccountsAsync()).Select(a => a.Balance));
        await using var db = api.CreateDbContext();
        Assert.Equal(2, await db.Entries.CountAsync(e => e.UserId == c.User.Id));
    }

    [Fact]
    public async Task Post_InAMonthBeforeTheClosedOne_Returns400()
    {
        var c = await ClosedPreviousMonthAsync();

        var response = await c.User.PostEntryAsync(Entry(InPreviousMonth(3).AddMonths(-5), Dr(c.Chart.Groceries.Id, 50), Cr(c.Chart.Cash.Id, 50)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Post_LastMomentOfClosedMonth_Returns400()
    {
        var c = await ClosedPreviousMonthAsync();

        // Later on the closing's own day than the closing (which is at 00:00 UTC).
        var response = await c.User.PostEntryAsync(Entry(FirstOfCurrentMonth().AddSeconds(-1), Dr(c.Chart.Groceries.Id, 50), Cr(c.Chart.Cash.Id, 50)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Post_FirstDayAfterClosedMonth_Returns201()
    {
        var c = await ClosedPreviousMonthAsync();

        var response = await c.User.PostEntryAsync(Entry(FirstOfCurrentMonth(), Dr(c.Chart.Groceries.Id, 50), Cr(c.Chart.Cash.Id, 50)));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task PostBulk_OneEntryInClosedMonth_Returns400AndSavesNone()
    {
        var c = await ClosedPreviousMonthAsync();

        var response = await c.User.Client.PostJson("/api/entry/bulk", new
        {
            entries = new[]
            {
                Entry(InCurrentMonth(), Dr(c.Chart.Groceries.Id, 10), Cr(c.Chart.Cash.Id, 10)),
                Entry(InPreviousMonth(15), Dr(c.Chart.Groceries.Id, 20), Cr(c.Chart.Cash.Id, 20)),
            }
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("posición 2", await ErrorOf(response));
        await using var db = api.CreateDbContext();
        Assert.Equal(2, await db.Entries.CountAsync(e => e.UserId == c.User.Id));
    }

    [Fact]
    public async Task Put_EntryInClosedMonth_Returns400EvenToMoveItOut()
    {
        var c = await ClosedPreviousMonthAsync();

        var sameMonth = await PutAsync(c.User, c.InClosedMonth.Id, Entry(InPreviousMonth(3), Dr(c.Chart.Cash.Id, 999), Cr(c.Chart.Salary.Id, 999)));
        var movedOut = await PutAsync(c.User, c.InClosedMonth.Id, Entry(InCurrentMonth(), Dr(c.Chart.Cash.Id, 100), Cr(c.Chart.Salary.Id, 100)));

        Assert.Equal(HttpStatusCode.BadRequest, sameMonth.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, movedOut.StatusCode);
        Assert.Equal(100m, await c.User.BalanceOfAsync(c.Chart.Cash.Id));
    }

    [Fact]
    public async Task Put_OpenEntryIntoClosedMonth_Returns400()
    {
        var c = await ClosedPreviousMonthAsync();
        var open = await c.User.CreateEntryAsync(InCurrentMonth(), Dr(c.Chart.Groceries.Id, 10), Cr(c.Chart.Cash.Id, 10));

        var response = await PutAsync(c.User, open.Id, Entry(InPreviousMonth(10), Dr(c.Chart.Groceries.Id, 10), Cr(c.Chart.Cash.Id, 10)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var stored = await (await c.User.Client.GetAsync($"/api/entry/{open.Id}")).ReadData<EntryResponseDto>();
        Assert.Equal(open.Date, stored.Date);
    }

    [Fact]
    public async Task Put_OpenEntryWithinOpenMonth_Returns200()
    {
        var c = await ClosedPreviousMonthAsync();
        var open = await c.User.CreateEntryAsync(InCurrentMonth(), Dr(c.Chart.Groceries.Id, 10), Cr(c.Chart.Cash.Id, 10));

        var response = await PutAsync(c.User, open.Id, Entry(FirstOfCurrentMonth(), Dr(c.Chart.Groceries.Id, 15), Cr(c.Chart.Cash.Id, 15)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(15m, await c.User.BalanceOfAsync(c.Chart.Groceries.Id));
    }

    [Fact]
    public async Task Delete_EntryInClosedMonth_Returns400AndKeepsIt()
    {
        var c = await ClosedPreviousMonthAsync();

        var response = await c.User.Client.DeleteAsync($"/api/entry/{c.InClosedMonth.Id}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.True(await db.Entries.AnyAsync(e => e.Id == c.InClosedMonth.Id));
        Assert.Equal(100m, await c.User.BalanceOfAsync(c.Chart.Cash.Id));
    }

    // ---- Isolation ----

    [Fact]
    public async Task AnotherUsersClosing_DoesNotCloseMyMonth()
    {
        await ClosedPreviousMonthAsync();
        var me = await api.CreateUserAsync();
        var chart = await me.CreateChartAsync();

        var response = await me.PostEntryAsync(Entry(InPreviousMonth(20), Dr(chart.Groceries.Id, 50), Cr(chart.Cash.Id, 50)));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task AnotherUsersClosing_PutAndDelete_Return404()
    {
        var c = await ClosedPreviousMonthAsync();
        var other = await api.CreateUserAsync();
        var otherChart = await other.CreateChartAsync();

        var put = await PutAsync(other, c.Closing.Id, Entry(InCurrentMonth(), Dr(otherChart.Cash.Id, 1), Cr(otherChart.Capital.Id, 1)));
        var delete = await other.Client.DeleteAsync($"/api/entry/{c.Closing.Id}");

        Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, delete.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.True(await db.Entries.AnyAsync(e => e.Id == c.Closing.Id));
    }

    // ---- MCP parity ----

    [Fact]
    public async Task Mcp_SameRulesAsRest()
    {
        var c = await ClosedPreviousMonthAsync();
        using var mcp = new McpSession(api, c.User.Id);
        var lines = new List<api.Mcp.EntryLineInput> { Debit(c.Chart.Groceries.Id, 50), Credit(c.Chart.Cash.Id, 50) };

        Assert.StartsWith("Validation error", await mcp.Entries.CreateEntry("x", InPreviousMonth(20), lines));
        Assert.StartsWith("Validation error", await mcp.Entries.UpdateEntry(c.InClosedMonth.Id, "x", InCurrentMonth(), lines));
        Assert.StartsWith("Validation error", await mcp.Entries.UpdateEntry(c.Closing.Id, "x", InCurrentMonth(), lines));
        Assert.StartsWith("Validation error", await mcp.Entries.DeleteEntry(c.InClosedMonth.Id));
        await using (var db = api.CreateDbContext())
            Assert.Equal(2, await db.Entries.CountAsync(e => e.UserId == c.User.Id));

        Assert.StartsWith("Created entry", await mcp.Entries.CreateEntry("x", InCurrentMonth(), lines));
        Assert.Equal("Entry deleted.", await mcp.Entries.DeleteEntry(c.Closing.Id));
        Assert.Equal("Entry deleted.", await mcp.Entries.DeleteEntry(c.InClosedMonth.Id));
    }

    [Fact]
    public async Task Mcp_DeleteOlderClosing_IsRejected()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var older = await InsertOlderClosingAsync(user, monthsBack: 2);
        await user.CreateEntryAsync(InPreviousMonth(3), Dr(chart.Cash.Id, 100), Cr(chart.Salary.Id, 100));
        using var mcp = new McpSession(api, user.Id);
        Assert.StartsWith("Created closing entry", await mcp.Entries.CloseMonth());

        var result = await mcp.Entries.DeleteEntry(older);

        Assert.StartsWith("Validation error", result);
        Assert.Contains("último cierre", result);
    }
}
