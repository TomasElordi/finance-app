using System.Net;
using api.DTOs;
using api.Mcp;
using api.Models.Enums;
using api.Services;
using api.Tests.Integration.Accounting;
using api.Tests.Integration.Cards;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static api.Tests.Integration.Cashflow.CashflowApi;

namespace api.Tests.Integration.Cashflow;

[Collection(ApiCollection.Name)]
public class CashflowEventTests(ApiFactory api)
{
    private static async Task<List<CashflowEventResponseDto>> ListAsync(TestUser user, int year = 2026, int month = 12) =>
        await (await user.Client.GetAsync($"/api/cashflow/events?year={year}&month={month}")).ReadData<List<CashflowEventResponseDto>>();

    [Fact]
    public async Task Create_Valid_IsSavedAndListedInItsMonth()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();

        var created = await user.CreateEventAsync(Event(chart.MercadoPago.Id, "2026-12-18", "  Aguinaldo  ", 5_000.50m, counterpartAccountId: chart.Salary.Id, repeats: true));

        Assert.Equal("Aguinaldo", created.Title);
        Assert.Equal("Mercado Pago", created.AccountName);
        Assert.Equal("Sueldo", created.CounterpartAccountName);
        Assert.False(created.Confirmed);
        var listed = Assert.Single(await ListAsync(user));
        Assert.Equal(created.Id, listed.Id);
        Assert.Equal(new DateOnly(2026, 12, 18), listed.Date);
        Assert.Equal(5_000.50m, listed.Amount);
        Assert.True(listed.Repeats);
        Assert.Empty(await ListAsync(user, 2027, 1));
    }

    public static TheoryData<string> InvalidEvents =>
    [
        "empty title", "long title", "zero", "negative", "3 decimals", "over max", "year 1999",
        "non-cash account", "archived account", "other user's account", "cash counterpart", "same counterpart", "other user's counterpart"
    ];

    [Theory]
    [MemberData(nameof(InvalidEvents))]
    public async Task Create_Invalid_Returns400AndSavesNothing(string invalid)
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        var stranger = await api.CreateUserAsync();
        var strangerChart = await stranger.CreateCashChartAsync();
        var archived = await user.CreateAccountAsync("Billetera vieja", NatureType.Asset, chart.MercadoPago.GroupId);
        Assert.Equal(HttpStatusCode.OK, (await user.Client.PostAsync($"/api/account/{archived.Id}/archive", null)).StatusCode);

        var cash = chart.MercadoPago.Id;
        var body = invalid switch
        {
            "empty title" => Event(cash, "2026-12-18", "   "),
            "long title" => Event(cash, "2026-12-18", new string('x', 201)),
            "zero" => Event(cash, "2026-12-18", amount: 0m),
            "negative" => Event(cash, "2026-12-18", amount: -5m),
            "3 decimals" => Event(cash, "2026-12-18", amount: 1.001m),
            "over max" => Event(cash, "2026-12-18", amount: Money.Max + 0.01m),
            "year 1999" => Event(cash, "1999-12-18"),
            "non-cash account" => Event(chart.FixedTerm.Id, "2026-12-18"),
            "archived account" => Event(archived.Id, "2026-12-18"),
            "other user's account" => Event(strangerChart.MercadoPago.Id, "2026-12-18"),
            "cash counterpart" => Event(cash, "2026-12-18", counterpartAccountId: chart.Cash.Id),
            "same counterpart" => Event(cash, "2026-12-18", counterpartAccountId: cash),
            "other user's counterpart" => Event(cash, "2026-12-18", counterpartAccountId: strangerChart.Salary.Id),
            _ => throw new ArgumentOutOfRangeException(nameof(invalid))
        };

        var response = await user.Client.PostJson("/api/cashflow/events", body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.False(await db.CashflowEvents.AnyAsync(e => e.UserId == user.Id));
    }

    [Fact]
    public async Task Create_InvalidType_Returns400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();

        var response = await user.Client.PostJson("/api/cashflow/events",
            new { date = "2026-12-18", title = "X", amount = 1m, type = "Sideways", accountId = chart.MercadoPago.Id });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Update_Pending_ReplacesEveryField()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        var created = await user.CreateEventAsync(Event(chart.MercadoPago.Id, "2026-12-18"));

        var response = await user.Client.PutJson($"/api/cashflow/events/{created.Id}",
            Event(chart.Cash.Id, "2026-12-20", "Cuota préstamo", 250m, CashflowEventType.Outflow));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = Assert.Single(await ListAsync(user));
        Assert.Equal("Cuota préstamo", updated.Title);
        Assert.Equal(CashflowEventType.Outflow, updated.Type);
        Assert.Equal(chart.Cash.Id, updated.AccountId);
        Assert.Equal(new DateOnly(2026, 12, 20), updated.Date);
        Assert.Null(updated.CounterpartAccountId);
    }

    [Fact]
    public async Task Confirm_Inflow_CreatesTheEntryAndLinksIt()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        var created = await user.CreateEventAsync(Event(chart.MercadoPago.Id, "2026-12-18", "Aguinaldo", 5_000m, counterpartAccountId: chart.Salary.Id));

        var response = await user.Client.PostJson($"/api/cashflow/events/{created.Id}/confirm", new { date = "2026-12-17" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var confirmed = await response.ReadData<CashflowEventResponseDto>();
        Assert.True(confirmed.Confirmed);
        Assert.Equal(5_000m, await user.BalanceOfAsync(chart.MercadoPago.Id));
        Assert.Equal(5_000m, await user.BalanceOfAsync(chart.Salary.Id));
        await using var db = api.CreateDbContext();
        var entry = await db.Entries.Include(e => e.EntryLines).SingleAsync(e => e.Id == confirmed.EntryId);
        Assert.Equal("Aguinaldo", entry.Title);
        Assert.Equal(new DateTime(2026, 12, 17, 0, 0, 0, DateTimeKind.Utc), entry.Date);
        Assert.Contains(entry.EntryLines, l => l.AccountId == chart.MercadoPago.Id && l.Type == EntryLineType.Debit);
        Assert.Contains(entry.EntryLines, l => l.AccountId == chart.Salary.Id && l.Type == EntryLineType.Credit);
    }

    [Fact]
    public async Task Confirm_Outflow_UsesTheCounterpartFromTheRequest()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        var created = await user.CreateEventAsync(Event(chart.MercadoPago.Id, "2026-12-18", "Plazo fijo", 300m, CashflowEventType.Outflow));

        var response = await user.Client.PostJson($"/api/cashflow/events/{created.Id}/confirm", new { counterpartAccountId = chart.FixedTerm.Id });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(-300m, await user.BalanceOfAsync(chart.MercadoPago.Id));
        Assert.Equal(300m, await user.BalanceOfAsync(chart.FixedTerm.Id));
        Assert.Equal(chart.FixedTerm.Id, (await response.ReadData<CashflowEventResponseDto>()).CounterpartAccountId);
    }

    [Fact]
    public async Task Confirm_WithoutCounterpart_Returns400AndBooksNothing()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        var created = await user.CreateEventAsync(Event(chart.MercadoPago.Id, "2026-12-18"));

        var response = await user.Client.PostAsync($"/api/cashflow/events/{created.Id}/confirm", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0m, await user.BalanceOfAsync(chart.MercadoPago.Id));
    }

    [Fact]
    public async Task Confirm_Twice_Returns409WithASingleEntry()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        var created = await user.CreateEventAsync(Event(chart.MercadoPago.Id, "2026-12-18", counterpartAccountId: chart.Salary.Id));
        await user.Client.PostJson($"/api/cashflow/events/{created.Id}/confirm", new { });

        var response = await user.Client.PostJson($"/api/cashflow/events/{created.Id}/confirm", new { });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(100m, await user.BalanceOfAsync(chart.MercadoPago.Id));
    }

    [Fact]
    public async Task Confirm_AtTheSameTime_BooksOnlyOneEntry()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        var created = await user.CreateEventAsync(Event(chart.MercadoPago.Id, "2026-12-18", counterpartAccountId: chart.Salary.Id));

        var responses = await Task.WhenAll(Enumerable.Range(0, 4)
            .Select(_ => user.Client.PostJson($"/api/cashflow/events/{created.Id}/confirm", new { })));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.All(responses, r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }));
        Assert.Equal(100m, await user.BalanceOfAsync(chart.MercadoPago.Id));
    }

    [Fact]
    public async Task Update_Confirmed_Returns409()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        var created = await user.CreateEventAsync(Event(chart.MercadoPago.Id, "2026-12-18", counterpartAccountId: chart.Salary.Id));
        await user.Client.PostJson($"/api/cashflow/events/{created.Id}/confirm", new { });

        var response = await user.Client.PutJson($"/api/cashflow/events/{created.Id}", Event(chart.MercadoPago.Id, "2026-12-18", amount: 999m));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task DeletingTheConfirmedEntry_MakesTheEventPendingAgain()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        var created = await user.CreateEventAsync(Event(chart.MercadoPago.Id, "2026-12-18", counterpartAccountId: chart.Salary.Id));
        var confirmed = await (await user.Client.PostJson($"/api/cashflow/events/{created.Id}/confirm", new { })).ReadData<CashflowEventResponseDto>();

        Assert.Equal(HttpStatusCode.NoContent, (await user.Client.DeleteAsync($"/api/entry/{confirmed.EntryId}")).StatusCode);

        var listed = Assert.Single(await ListAsync(user));
        Assert.False(listed.Confirmed);
        Assert.Null(listed.EntryId);
    }

    [Fact]
    public async Task Delete_Confirmed_KeepsTheEntry()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        var created = await user.CreateEventAsync(Event(chart.MercadoPago.Id, "2026-12-18", counterpartAccountId: chart.Salary.Id));
        await user.Client.PostJson($"/api/cashflow/events/{created.Id}/confirm", new { });

        Assert.Equal(HttpStatusCode.NoContent, (await user.Client.DeleteAsync($"/api/cashflow/events/{created.Id}")).StatusCode);

        Assert.Empty(await ListAsync(user));
        Assert.Equal(100m, await user.BalanceOfAsync(chart.MercadoPago.Id));
    }

    [Fact]
    public async Task Replicate_CopiesRepeatingEventsOnceAndClampsTheDay()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        await user.CreateEventAsync(Event(chart.MercadoPago.Id, "2027-01-31", "Sueldo", 3_000m, repeats: true));
        await user.CreateEventAsync(Event(chart.MercadoPago.Id, "2027-01-10", "Devolución Francisca", 200m));

        var response = await user.Client.PostAsync("/api/cashflow/events/replicate-previous?year=2027&month=2", null);
        var again = await user.Client.PostAsync("/api/cashflow/events/replicate-previous?year=2027&month=2", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var copy = Assert.Single(await response.ReadData<List<CashflowEventResponseDto>>());
        Assert.Equal("Sueldo", copy.Title);
        Assert.Equal(new DateOnly(2027, 2, 28), copy.Date);
        Assert.True(copy.Repeats);
        Assert.False(copy.Confirmed);
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Single(await ListAsync(user, 2027, 2));
    }

    [Fact]
    public async Task Replicate_NothingRepeating_Returns400()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.PostAsync("/api/cashflow/events/replicate-previous?year=2027&month=2", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task OtherUsersEvent_CantBeReadEditedConfirmedOrDeleted()
    {
        var owner = await api.CreateUserAsync();
        var chart = await owner.CreateCashChartAsync();
        var created = await owner.CreateEventAsync(Event(chart.MercadoPago.Id, "2026-12-18", counterpartAccountId: chart.Salary.Id));
        var other = await api.CreateUserAsync();
        var otherChart = await other.CreateCashChartAsync();

        Assert.Empty(await ListAsync(other));
        Assert.Equal(HttpStatusCode.NotFound, (await other.Client.PutJson($"/api/cashflow/events/{created.Id}", Event(otherChart.MercadoPago.Id, "2026-12-18"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Client.PostJson($"/api/cashflow/events/{created.Id}/confirm", new { counterpartAccountId = otherChart.Salary.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Client.DeleteAsync($"/api/cashflow/events/{created.Id}")).StatusCode);

        var listed = Assert.Single(await ListAsync(owner));
        Assert.False(listed.Confirmed);
        Assert.Equal(100m, listed.Amount);
    }

    // ---- MCP ----

    [Fact]
    public async Task Mcp_CreateAndConfirm_BehaveLikeRest()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        using var scope = new McpToolScope(api, user.Id);
        var tools = Tools(scope);

        var created = Assert.IsType<CashflowEventResponseDto>(await tools.CreateCashflowEvent(
            new DateOnly(2026, 12, 18), "Aguinaldo", 500m, CashflowEventType.Inflow, chart.MercadoPago.Id, chart.Salary.Id));
        var confirmed = Assert.IsType<CashflowEventResponseDto>(await tools.ConfirmCashflowEvent(created.Id));
        var again = await tools.ConfirmCashflowEvent(created.Id);

        Assert.True(confirmed.Confirmed);
        Assert.StartsWith("Conflict:", Assert.IsType<string>(again));
        Assert.Equal(500m, await user.BalanceOfAsync(chart.MercadoPago.Id));
    }

    [Fact]
    public async Task Mcp_InvalidEvent_ReturnsTheSameValidationErrorAsRest()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        using var scope = new McpToolScope(api, user.Id);

        var result = await Tools(scope).CreateCashflowEvent(new DateOnly(2026, 12, 18), "X", 1m, CashflowEventType.Inflow, chart.FixedTerm.Id);

        Assert.StartsWith("Validation error:", Assert.IsType<string>(result));
    }

    [Fact]
    public async Task Mcp_GetCashflow_FutureMonth_ReturnsValidationError()
    {
        var user = await api.CreateUserAsync();
        using var scope = new McpToolScope(api, user.Id);

        var result = await Tools(scope).GetCashflow(2100, 12);

        Assert.StartsWith("Validation error:", Assert.IsType<string>(result));
    }

    internal static CashflowTools Tools(McpToolScope scope) => new(
        scope.Service<ICashflowService>(),
        scope.Service<ICashflowEventService>(),
        scope.Service<ICreditCardService>(),
        scope.Service<IAccountService>(),
        scope.Accessor,
        TimeProvider.System);
}
