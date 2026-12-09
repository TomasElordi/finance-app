using System.Net;
using api.DTOs;
using api.Models.Enums;
using api.Tests.Integration.Accounting;
using api.Tests.Integration.Budget;
using api.Tests.Integration.Cards;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static api.Tests.Integration.Accounting.AccountingApi;
using static api.Tests.Integration.Cashflow.CashflowApi;

namespace api.Tests.Integration.Cashflow;

// Registering the payment of a card statement as an entry, from the card section.
[Collection(ApiCollection.Name)]
public class CardStatementPaymentTests(ApiFactory api)
{
    private static string PaymentsUrl(int year = 2026, int month = 12) => $"/api/card/statements/{year}/{month}/payments";

    private static string PayUrl(Guid cardId, int year = 2026, int month = 12) =>
        $"/api/card/cards/{cardId}/statements/{year}/{month}/payment";

    // December's statement: Supermercado 400, Luz 100 - 20 of credit, plus 50 of someone else's
    // and 30 without an account. Total 560: 400 + 80 to the user's accounts, 80 unassigned.
    private async Task<(TestUser User, CashChart Chart, CreditCardResponseDto Card)> ArrangeAsync(bool withLiability = true)
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        await user.CreateEntryAsync(Day(2026, 11, 20), Dr(chart.MercadoPago.Id, 10_000), Cr(chart.Capital.Id, 10_000));
        var card = await user.CreateCardAsync(Card(chart.MercadoPago.Id, dueDay: 20, liabilityAccountId: withLiability ? chart.Card.Id : null));
        await user.CreateItem(CardApi.Item(amount: 400m, year: 2026, month: 12, accountId: chart.Groceries.Id));
        await user.CreateItem(CardApi.Item(amount: 100m, year: 2026, month: 12, accountId: chart.Power.Id));
        await user.CreateItem(CardApi.Item(amount: 20m, year: 2026, month: 12, accountId: chart.Power.Id, type: CardItemType.Credit));
        var person = await user.CreatePerson("Francisca");
        await user.CreateItem(CardApi.Item(amount: 50m, year: 2026, month: 12, accountId: chart.Groceries.Id, personId: person.Id));
        await user.CreateItem(CardApi.Item(amount: 30m, year: 2026, month: 12));
        return (user, chart, card);
    }

    private static async Task<CardStatementPaymentDto> GetStatementAsync(TestUser user, Guid cardId)
    {
        var response = await user.Client.GetAsync(PaymentsUrl());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return Assert.Single(await response.ReadData<List<CardStatementPaymentDto>>(), s => s.CardId == cardId);
    }

    private async Task<List<(Guid AccountId, decimal Amount, EntryLineType Type)>> LinesAsync(Guid entryId)
    {
        await using var db = api.CreateDbContext();
        return (await db.EntryLines.Where(l => l.EntryId == entryId).ToListAsync())
            .Select(l => (l.AccountId, l.Amount, l.Type))
            .OrderBy(l => l.Type).ThenBy(l => l.Amount)
            .ToList();
    }

    [Fact]
    public async Task GetPayments_ShowsTheBreakdownOfTheStatement()
    {
        var (user, chart, card) = await ArrangeAsync();

        var statement = await GetStatementAsync(user, card.Id);

        Assert.Equal(560m, statement.Total);
        Assert.Equal(new DateOnly(2026, 12, 20), statement.DueDate);
        Assert.Equal(chart.MercadoPago.Id, statement.PaymentAccountId);
        Assert.Equal(chart.Card.Id, statement.LiabilityAccountId);
        Assert.False(statement.Paid);
        Assert.Null(statement.EntryId);
        Assert.Equal(80m, statement.Unassigned);
        Assert.Equal(2, statement.Lines.Count);
        Assert.Contains(statement.Lines, l => l.AccountId == chart.Groceries.Id && l.Amount == 400m && l.AccountName == "Supermercado");
        Assert.Contains(statement.Lines, l => l.AccountId == chart.Power.Id && l.Amount == 80m);
    }

    [Fact]
    public async Task GetPayments_OnlyTheUsersCards()
    {
        await ArrangeAsync();
        var other = await api.CreateUserAsync();

        var response = await other.Client.GetAsync(PaymentsUrl());

        Assert.Empty(await response.ReadData<List<CardStatementPaymentDto>>());
    }

    [Fact]
    public async Task Register_BooksTheEntry_AndMarksTheStatementPaid()
    {
        var (user, chart, card) = await ArrangeAsync();

        var response = await user.Client.PostJson(PayUrl(card.Id), new { });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var statement = await response.ReadData<CardStatementPaymentDto>();
        Assert.True(statement.Paid);
        var entryId = Assert.NotNull(statement.EntryId);
        var lines = await LinesAsync(entryId);
        Assert.Equal(4, lines.Count);
        Assert.Contains((chart.Groceries.Id, 400m, EntryLineType.Debit), lines);
        Assert.Contains((chart.Power.Id, 80m, EntryLineType.Debit), lines);
        Assert.Contains((chart.Card.Id, 80m, EntryLineType.Debit), lines);
        Assert.Contains((chart.MercadoPago.Id, 560m, EntryLineType.Credit), lines);
        await using var db = api.CreateDbContext();
        var entry = await db.Entries.SingleAsync(e => e.Id == entryId);
        Assert.Equal(user.Id, entry.UserId);
        Assert.Equal(new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc), entry.Date);
        Assert.Equal("Pago tarjeta Visa – diciembre 2026", entry.Title);

        await using var app = api.At(Dec9);
        var flow = await app.ClientFor(user).GetCashflowAsync(2026, 12);
        var cashflowStatement = Assert.Single(flow.CardStatements, s => s.Month == 12);
        Assert.True(cashflowStatement.Paid);
        Assert.Equal(entryId, cashflowStatement.EntryId);
    }

    [Fact]
    public async Task Register_WithDateAndAccounts_UsesThem()
    {
        var (user, chart, card) = await ArrangeAsync(withLiability: false);
        await user.CreateEntryAsync(Day(2026, 11, 20), Dr(chart.Cash.Id, 1_000), Cr(chart.Capital.Id, 1_000));

        var response = await user.Client.PostJson(PayUrl(card.Id),
            new { date = "2026-12-05", paymentAccountId = chart.Cash.Id, unassignedAccountId = chart.FixedTerm.Id });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var entryId = (await response.ReadData<CardStatementPaymentDto>()).EntryId!.Value;
        var lines = await LinesAsync(entryId);
        Assert.Contains((chart.Cash.Id, 560m, EntryLineType.Credit), lines);
        Assert.Contains((chart.FixedTerm.Id, 80m, EntryLineType.Debit), lines);
        await using var db = api.CreateDbContext();
        Assert.Equal(new DateTime(2026, 12, 5, 0, 0, 0, DateTimeKind.Utc), (await db.Entries.SingleAsync(e => e.Id == entryId)).Date);
    }

    [Fact]
    public async Task Register_CreditsAboveExpensesInAnAccount_GoToTheCredit()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        var card = await user.CreateCardAsync(Card(chart.MercadoPago.Id, dueDay: 20));
        await user.CreateItem(CardApi.Item(amount: 300m, year: 2026, month: 12, accountId: chart.Groceries.Id));
        await user.CreateItem(CardApi.Item(amount: 50m, year: 2026, month: 12, accountId: chart.Power.Id, type: CardItemType.Credit));

        var response = await user.Client.PostJson(PayUrl(card.Id), new { });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var lines = await LinesAsync((await response.ReadData<CardStatementPaymentDto>()).EntryId!.Value);
        Assert.Equal(3, lines.Count);
        Assert.Contains((chart.Groceries.Id, 300m, EntryLineType.Debit), lines);
        Assert.Contains((chart.Power.Id, 50m, EntryLineType.Credit), lines);
        Assert.Contains((chart.MercadoPago.Id, 250m, EntryLineType.Credit), lines);
    }

    [Fact]
    public async Task Register_UnassignedItemsWithoutLiability_NeedAnAccount()
    {
        var (user, _, card) = await ArrangeAsync(withLiability: false);

        var response = await user.Client.PostJson(PayUrl(card.Id), new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.False(await db.CardStatementPayments.AnyAsync(p => p.CardId == card.Id));
        Assert.False(await db.Entries.AnyAsync(e => e.UserId == user.Id && e.Title.StartsWith("Pago tarjeta")));
    }

    public static TheoryData<string> InvalidRequests => new()
    {
        "payment-not-cash",
        "payment-other-user",
        "unassigned-other-user",
        "unassigned-is-payment",
        "payment-is-item-account",
        "archived-payment",
    };

    [Theory]
    [MemberData(nameof(InvalidRequests))]
    public async Task Register_InvalidAccounts_Return400AndBookNothing(string scenario)
    {
        var (user, chart, card) = await ArrangeAsync(withLiability: false);
        var other = await api.CreateUserAsync();
        var otherChart = await other.CreateCashChartAsync();
        if (scenario == "archived-payment")
            Assert.Equal(HttpStatusCode.OK, (await user.Client.PostJson($"/api/account/{chart.Cash.Id}/archive", new { })).StatusCode);
        object body = scenario switch
        {
            "payment-not-cash" => new { paymentAccountId = chart.FixedTerm.Id, unassignedAccountId = chart.Card.Id },
            "payment-other-user" => new { paymentAccountId = otherChart.MercadoPago.Id, unassignedAccountId = chart.Card.Id },
            "unassigned-other-user" => new { unassignedAccountId = otherChart.Card.Id },
            "unassigned-is-payment" => new { unassignedAccountId = chart.MercadoPago.Id },
            "payment-is-item-account" => new { paymentAccountId = chart.Groceries.Id, unassignedAccountId = chart.Card.Id },
            "archived-payment" => new { paymentAccountId = chart.Cash.Id, unassignedAccountId = chart.Card.Id },
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };

        var response = await user.Client.PostJson(PayUrl(card.Id), body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.False(await db.CardStatementPayments.AnyAsync(p => p.CardId == card.Id));
    }

    [Fact]
    public async Task Register_EmptyStatement_Returns400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        var card = await user.CreateCardAsync(Card(chart.MercadoPago.Id));

        var response = await user.Client.PostJson(PayUrl(card.Id), new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(2026, 13)]
    [InlineData(2026, 0)]
    [InlineData(1999, 5)]
    public async Task Register_InvalidPeriod_Returns400(int year, int month)
    {
        var (user, _, card) = await ArrangeAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await user.Client.PostJson(PayUrl(card.Id, year, month), new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await user.Client.GetAsync(PaymentsUrl(year, month))).StatusCode);
    }

    [Fact]
    public async Task Register_OtherUsersCard_Returns404AndBooksNothing()
    {
        var (owner, _, card) = await ArrangeAsync();
        var other = await api.CreateUserAsync();

        var response = await other.Client.PostJson(PayUrl(card.Id), new { });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.False(await db.CardStatementPayments.AnyAsync(p => p.CardId == card.Id));
        Assert.False(await db.Entries.AnyAsync(e => e.UserId == other.Id));
    }

    [Fact]
    public async Task Register_Twice_Returns409()
    {
        var (user, _, card) = await ArrangeAsync();
        Assert.Equal(HttpStatusCode.OK, (await user.Client.PostJson(PayUrl(card.Id), new { })).StatusCode);

        var response = await user.Client.PostJson(PayUrl(card.Id), new { });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.Equal(1, await db.Entries.CountAsync(e => e.UserId == user.Id && e.Title.StartsWith("Pago tarjeta")));
    }

    [Fact]
    public async Task Register_Concurrently_BooksOneEntry()
    {
        var (user, _, card) = await ArrangeAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => user.Client.PostJson(PayUrl(card.Id), new { })));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.OK), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        await using var db = api.CreateDbContext();
        Assert.Equal(1, await db.Entries.CountAsync(e => e.UserId == user.Id && e.Title.StartsWith("Pago tarjeta")));
        Assert.Equal(1, await db.CardStatementPayments.CountAsync(p => p.CardId == card.Id));
    }

    [Fact]
    public async Task Register_AfterMarkingPaidByHand_AddsTheEntryToThatRecord()
    {
        var (user, _, card) = await ArrangeAsync();
        await user.Client.PutJson($"/api/card/cards/{card.Id}/statements/2026/12/paid", new { paid = true });

        var response = await user.Client.PostJson(PayUrl(card.Id), new { });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using var db = api.CreateDbContext();
        var payment = await db.CardStatementPayments.SingleAsync(p => p.CardId == card.Id);
        Assert.Equal((await response.ReadData<CardStatementPaymentDto>()).EntryId, payment.EntryId);
    }

    [Fact]
    public async Task Register_WhenPaidThroughTheLiability_Returns409()
    {
        var (user, chart, card) = await ArrangeAsync();
        await user.CreateEntryAsync(Day(2026, 12, 7), Dr(chart.Card.Id, 560), Cr(chart.MercadoPago.Id, 560));

        var response = await user.Client.PostJson(PayUrl(card.Id), new { });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task DeletingTheEntry_MakesTheStatementPendingAgain()
    {
        var (user, _, card) = await ArrangeAsync();
        var entryId = (await (await user.Client.PostJson(PayUrl(card.Id), new { })).ReadData<CardStatementPaymentDto>()).EntryId!.Value;

        Assert.Equal(HttpStatusCode.NoContent, (await user.Client.DeleteAsync($"/api/entry/{entryId}")).StatusCode);

        var statement = await GetStatementAsync(user, card.Id);
        Assert.False(statement.Paid);
        Assert.Null(statement.EntryId);
        Assert.Equal(HttpStatusCode.OK, (await user.Client.PostJson(PayUrl(card.Id), new { })).StatusCode);
    }

    [Fact]
    public async Task UnmarkingARegisteredPayment_Returns409()
    {
        var (user, _, card) = await ArrangeAsync();
        await user.Client.PostJson(PayUrl(card.Id), new { });

        var response = await user.Client.PutJson($"/api/card/cards/{card.Id}/statements/2026/12/paid", new { paid = false });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.NotNull((await GetStatementAsync(user, card.Id)).EntryId);
    }

    [Fact]
    public async Task Cashflow_AfterThePayment_CountsNothingTwice()
    {
        var (user, chart, card) = await ArrangeAsync();
        Assert.Equal(HttpStatusCode.OK, (await BudgetTests.UpsertAsync(user, BudgetTests.Item(chart.Power.Id, 2026, 12, 400))).StatusCode);
        await user.SetExpectedDayAsync(chart.Power.Id, 25);
        await using var app = api.At(Dec9);
        var client = app.ClientFor(user);
        // Card 560 on the 20th, and Luz's budget minus the 80 already on the card.
        var before = await client.GetCashflowAsync(2026, 12);
        Assert.Equal(10_000m - 560m - 320m, before.MonthEndBalance);

        Assert.Equal(HttpStatusCode.OK, (await client.PostJson(PayUrl(card.Id), new { date = "2026-12-05" })).StatusCode);

        var after = await client.GetCashflowAsync(2026, 12);
        Assert.Equal(before.MonthEndBalance, after.MonthEndBalance);
        Assert.Equal(10_000m - 560m, after.CurrentBalance);
        Assert.DoesNotContain(after.Days.SelectMany(d => d.Movements), m => m.Kind == CashflowMovementKind.Card);
    }

    [Fact]
    public async Task Mcp_RegisterCardStatementPayment_AppliesTheSameRules()
    {
        var (user, chart, card) = await ArrangeAsync();
        var other = await api.CreateUserAsync();
        object preview, result, again, foreign;
        using (var scope = new McpToolScope(api, user.Id))
            preview = await CashflowEventTests.Tools(scope).GetCardStatementPayments(2026, 12);
        using (var scope = new McpToolScope(api, user.Id))
            result = await CashflowEventTests.Tools(scope).RegisterCardStatementPayment(card.Id, 2026, 12, new DateOnly(2026, 12, 18));
        using (var scope = new McpToolScope(api, user.Id))
            again = await CashflowEventTests.Tools(scope).RegisterCardStatementPayment(card.Id, 2026, 12);
        using (var scope = new McpToolScope(api, other.Id))
            foreign = await CashflowEventTests.Tools(scope).RegisterCardStatementPayment(card.Id, 2026, 12);

        Assert.Equal(560m, Assert.Single(Assert.IsType<List<CardStatementPaymentDto>>(preview)).Total);
        var paid = Assert.IsType<CardStatementPaymentDto>(result);
        Assert.NotNull(paid.EntryId);
        Assert.StartsWith("Conflict:", Assert.IsType<string>(again));
        Assert.StartsWith("Not found:", Assert.IsType<string>(foreign));
        Assert.Contains((chart.MercadoPago.Id, 560m, EntryLineType.Credit), await LinesAsync(paid.EntryId!.Value));
    }
}
