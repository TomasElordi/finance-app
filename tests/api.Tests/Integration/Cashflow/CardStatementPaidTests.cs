using System.Net;
using api.DTOs;
using api.Models.Enums;
using api.Tests.Integration.Accounting;
using api.Tests.Integration.Cards;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static api.Tests.Integration.Accounting.AccountingApi;
using static api.Tests.Integration.Cashflow.CashflowApi;

namespace api.Tests.Integration.Cashflow;

// Marking a card statement as paid by hand, when the payment isn't booked against the card's
// liability account.
[Collection(ApiCollection.Name)]
public class CardStatementPaidTests(ApiFactory api)
{
    private static string PaidUrl(Guid cardId, int year = 2026, int month = 12) =>
        $"/api/card/cards/{cardId}/statements/{year}/{month}/paid";

    private async Task<(TestUser User, CashChart Chart, CreditCardResponseDto Card)> ArrangeAsync(Guid? liability = null, int dueDay = 20)
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        await user.CreateEntryAsync(Day(2026, 11, 20), Dr(chart.MercadoPago.Id, 1_000), Cr(chart.Capital.Id, 1_000));
        var card = await user.CreateCardAsync(Card(chart.MercadoPago.Id, dueDay: dueDay, liabilityAccountId: liability == Guid.Empty ? chart.Card.Id : liability));
        await user.CreateItem(CardApi.Item(amount: 300m, year: 2026, month: 12));
        return (user, chart, card);
    }

    private static IEnumerable<CashflowMovementDto> CardMovements(CashflowDto flow) =>
        flow.Days.SelectMany(d => d.Movements).Where(m => m.Kind == CashflowMovementKind.Card);

    [Fact]
    public async Task MarkPaid_StopsProjectingThatMonth_AndUnmarkingBringsItBack()
    {
        var (user, _, card) = await ArrangeAsync();
        await using var app = api.At(Dec9);
        var client = app.ClientFor(user);

        var before = await client.GetCashflowAsync(2026, 12);
        var statement = Assert.Single(before.CardStatements, s => s.Month == 12);
        Assert.False(statement.Paid);
        Assert.Equal(new DateOnly(2026, 12, 20), statement.DueDate);
        Assert.Equal(300m, statement.Amount);
        Assert.Equal(700m, before.MonthEndBalance);

        var response = await client.PutJson(PaidUrl(card.Id), new { paid = true });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True((await response.ReadData<CardStatementPaidResponseDto>()).Paid);

        var paid = await client.GetCashflowAsync(2026, 12);
        Assert.DoesNotContain(CardMovements(paid), m => m.Title.Contains("Visa"));
        Assert.Equal(1_000m, paid.MonthEndBalance);
        var paidStatement = Assert.Single(paid.CardStatements, s => s.Month == 12);
        Assert.True(paidStatement.Paid);
        Assert.False(paidStatement.PaidByLiability);

        Assert.Equal(HttpStatusCode.OK, (await client.PutJson(PaidUrl(card.Id), new { paid = false })).StatusCode);
        var unmarked = await client.GetCashflowAsync(2026, 12);
        Assert.Single(CardMovements(unmarked));
        Assert.Equal(700m, unmarked.MonthEndBalance);
    }

    [Fact]
    public async Task MarkPaid_OnlyAffectsThatMonth()
    {
        // Due on the 10th, so January's statement falls inside the projection window too.
        var (user, _, card) = await ArrangeAsync(dueDay: 10);
        await user.CreateItem(CardApi.Item(amount: 50m, year: 2027, month: 1));
        await using var app = api.At(Dec9);
        var client = app.ClientFor(user);

        await client.PutJson(PaidUrl(card.Id), new { paid = true });
        var flow = await client.GetCashflowAsync(2026, 12);

        var january = Assert.Single(flow.CardStatements, s => s.Month == 1);
        Assert.False(january.Paid);
        Assert.Contains(CardMovements(flow), m => m.Amount == -50m);
    }

    [Fact]
    public async Task MarkPaid_Twice_KeepsOneRecord()
    {
        var (user, _, card) = await ArrangeAsync();

        Assert.Equal(HttpStatusCode.OK, (await user.Client.PutJson(PaidUrl(card.Id), new { paid = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await user.Client.PutJson(PaidUrl(card.Id), new { paid = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await user.Client.PutJson(PaidUrl(card.Id), new { paid = false })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await user.Client.PutJson(PaidUrl(card.Id), new { paid = false })).StatusCode);

        await using var db = api.CreateDbContext();
        Assert.Equal(0, await db.CardStatementPayments.CountAsync(p => p.CardId == card.Id));
    }

    [Fact]
    public async Task MarkPaid_Concurrently_KeepsOneRecord()
    {
        var (user, _, card) = await ArrangeAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => user.Client.PutJson(PaidUrl(card.Id), new { paid = true })));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        await using var db = api.CreateDbContext();
        Assert.Equal(1, await db.CardStatementPayments.CountAsync(p => p.CardId == card.Id));
    }

    [Fact]
    public async Task PaidThroughLiability_IsFlaggedAsSuch()
    {
        var (user, chart, _) = await ArrangeAsync(liability: Guid.Empty);
        await user.CreateEntryAsync(Day(2026, 12, 7), Dr(chart.Card.Id, 300), Cr(chart.MercadoPago.Id, 300));
        await using var app = api.At(Dec9);

        var flow = await app.ClientFor(user).GetCashflowAsync(2026, 12);

        var statement = Assert.Single(flow.CardStatements, s => s.Month == 12);
        Assert.True(statement.Paid);
        Assert.True(statement.PaidByLiability);
    }

    [Theory]
    [InlineData(2026, 13)]
    [InlineData(2026, 0)]
    [InlineData(1999, 5)]
    public async Task MarkPaid_InvalidPeriod_Returns400(int year, int month)
    {
        var (user, _, card) = await ArrangeAsync();

        var response = await user.Client.PutJson(PaidUrl(card.Id, year, month), new { paid = true });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task MarkPaid_OtherUsersCard_Returns404AndChangesNothing()
    {
        var (owner, _, card) = await ArrangeAsync();
        var other = await api.CreateUserAsync();

        var response = await other.Client.PutJson(PaidUrl(card.Id), new { paid = true });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.False(await db.CardStatementPayments.AnyAsync(p => p.CardId == card.Id));
    }

    [Fact]
    public async Task MarkPaid_UnknownCard_Returns404()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.PutJson(PaidUrl(Guid.NewGuid()), new { paid = true });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task DeleteCard_ForgetsItsPayments()
    {
        var (user, _, card) = await ArrangeAsync();
        await user.Client.PutJson(PaidUrl(card.Id), new { paid = true });

        Assert.Equal(HttpStatusCode.NoContent, (await user.Client.DeleteAsync($"/api/card/cards/{card.Id}")).StatusCode);

        await using var db = api.CreateDbContext();
        Assert.False(await db.CardStatementPayments.AnyAsync(p => p.CardId == card.Id));
    }

    [Fact]
    public async Task Mcp_SetCardStatementPaid_AppliesTheSameRules()
    {
        var (user, _, card) = await ArrangeAsync();
        var other = await api.CreateUserAsync();
        object result, invalid, foreign;
        using (var scope = new McpToolScope(api, user.Id))
        {
            result = await CashflowEventTests.Tools(scope).SetCardStatementPaid(card.Id, 2026, 12);
            invalid = await CashflowEventTests.Tools(scope).SetCardStatementPaid(card.Id, 2026, 13);
        }
        using (var otherScope = new McpToolScope(api, other.Id))
            foreign = await CashflowEventTests.Tools(otherScope).SetCardStatementPaid(card.Id, 2026, 11);

        Assert.True(Assert.IsType<CardStatementPaidResponseDto>(result).Paid);
        Assert.StartsWith("Validation error:", Assert.IsType<string>(invalid));
        Assert.StartsWith("Not found:", Assert.IsType<string>(foreign));
        await using var db = api.CreateDbContext();
        Assert.Equal(12, (await db.CardStatementPayments.SingleAsync(p => p.CardId == card.Id)).Month);
    }
}
