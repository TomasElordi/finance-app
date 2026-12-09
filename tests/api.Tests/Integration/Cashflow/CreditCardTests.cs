using System.Net;
using api.DTOs;
using api.Models.Enums;
using api.Tests.Integration.Accounting;
using api.Tests.Integration.Cards;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static api.Tests.Integration.Cashflow.CashflowApi;

namespace api.Tests.Integration.Cashflow;

[Collection(ApiCollection.Name)]
public class CreditCardTests(ApiFactory api)
{
    private static async Task<List<CreditCardResponseDto>> ListAsync(TestUser user) =>
        await (await user.Client.GetAsync("/api/card/cards")).ReadData<List<CreditCardResponseDto>>();

    [Fact]
    public async Task Create_Valid_IsListedWithItsAccounts()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();

        var card = await user.CreateCardAsync(Card(chart.MercadoPago.Id, "  Visa BBVA ", 25, 7, chart.Card.Id));

        Assert.Equal("Visa BBVA", card.Name);
        var listed = Assert.Single(await ListAsync(user));
        Assert.Equal(25, listed.ClosingDay);
        Assert.Equal(7, listed.DueDay);
        Assert.Equal("Mercado Pago", listed.PaymentAccountName);
        Assert.Equal("Tarjeta", listed.LiabilityAccountName);
    }

    [Fact]
    public async Task Create_FirstCard_TakesTheItemsWithoutACard()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        var item = await user.CreateItem(CardApi.Item(year: 2026, month: 12));

        var first = await user.CreateCardAsync(Card(chart.MercadoPago.Id, "Visa"));
        var second = await user.CreateCardAsync(Card(chart.MercadoPago.Id, "Master"));

        var statement = await user.Statement(2026, 12);
        Assert.Equal(first.Id, Assert.Single(statement.Items).CardId);
        Assert.Equal("Visa", statement.Items[0].CardName);
        Assert.Empty((await (await user.Client.GetAsync($"/api/card/statement?year=2026&month=12&cardId={second.Id}")).ReadData<CardStatementDto>()).Items);
        Assert.Equal(item.Id, statement.Items[0].Id);
    }

    [Fact]
    public async Task CreateItem_WithSeveralCards_GoesToTheRequestedOneOrNone()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        await user.CreateCardAsync(Card(chart.MercadoPago.Id, "Visa"));
        var master = await user.CreateCardAsync(Card(chart.MercadoPago.Id, "Master"));

        var withCard = await user.Client.PostJson("/api/card/items", new
        {
            Name = "Compra", Amount = 10m, Type = CardItemType.Expense, Year = 2026, Month = 12, CardId = master.Id
        });
        var withoutCard = await user.CreateItem(CardApi.Item(year: 2026, month: 12));

        Assert.Equal(master.Id, (await withCard.ReadData<CardItemResponseDto>()).CardId);
        Assert.Null(withoutCard.CardId);
    }

    [Fact]
    public async Task UpdateItem_WithoutCardId_KeepsItsCard()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        var card = await user.CreateCardAsync(Card(chart.MercadoPago.Id));
        var item = await user.CreateItem(CardApi.Item(year: 2026, month: 12));
        await user.CreateCardAsync(Card(chart.MercadoPago.Id, "Master"));

        var response = await user.Client.PutJson($"/api/card/items/{item.Id}", CardApi.Item(name: "Otra", year: 2026, month: 12));

        Assert.Equal(card.Id, (await response.ReadData<CardItemResponseDto>()).CardId);
    }

    [Fact]
    public async Task CreateItem_OtherUsersCard_Returns400()
    {
        var owner = await api.CreateUserAsync();
        var ownerChart = await owner.CreateCashChartAsync();
        var card = await owner.CreateCardAsync(Card(ownerChart.MercadoPago.Id));
        var other = await api.CreateUserAsync();

        var response = await other.Client.PostJson("/api/card/items", new
        {
            Name = "Compra", Amount = 10m, Type = CardItemType.Expense, Year = 2026, Month = 12, CardId = card.Id
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    public static TheoryData<string> InvalidCards =>
        ["empty name", "long name", "closing 0", "due 32", "non-cash payment", "other user's payment", "non-liability", "other user's liability"];

    [Theory]
    [MemberData(nameof(InvalidCards))]
    public async Task Create_Invalid_Returns400(string invalid)
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        var stranger = await api.CreateUserAsync();
        var strangerChart = await stranger.CreateCashChartAsync();
        var pay = chart.MercadoPago.Id;

        var body = invalid switch
        {
            "empty name" => Card(pay, " "),
            "long name" => Card(pay, new string('x', 101)),
            "closing 0" => Card(pay, closingDay: 0),
            "due 32" => Card(pay, dueDay: 32),
            "non-cash payment" => Card(chart.FixedTerm.Id),
            "other user's payment" => Card(strangerChart.MercadoPago.Id),
            "non-liability" => Card(pay, liabilityAccountId: chart.Groceries.Id),
            "other user's liability" => Card(pay, liabilityAccountId: strangerChart.Card.Id),
            _ => throw new ArgumentOutOfRangeException(nameof(invalid))
        };

        var response = await user.Client.PostJson("/api/card/cards", body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await ListAsync(user));
    }

    [Fact]
    public async Task Delete_LeavesItsItemsWithoutACard()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        var card = await user.CreateCardAsync(Card(chart.MercadoPago.Id));
        await user.CreateItem(CardApi.Item(year: 2026, month: 12));

        Assert.Equal(HttpStatusCode.NoContent, (await user.Client.DeleteAsync($"/api/card/cards/{card.Id}")).StatusCode);

        Assert.Null(Assert.Single((await user.Statement(2026, 12)).Items).CardId);
    }

    [Fact]
    public async Task DeleteAccount_UsedByACard_Returns409()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        await user.CreateCardAsync(Card(chart.MercadoPago.Id));

        var response = await user.Client.DeleteAsync($"/api/account/{chart.MercadoPago.Id}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task OtherUsersCard_CantBeListedEditedOrDeleted()
    {
        var owner = await api.CreateUserAsync();
        var chart = await owner.CreateCashChartAsync();
        var card = await owner.CreateCardAsync(Card(chart.MercadoPago.Id));
        var other = await api.CreateUserAsync();
        var otherChart = await other.CreateCashChartAsync();

        Assert.Empty(await ListAsync(other));
        Assert.Equal(HttpStatusCode.NotFound, (await other.Client.PutJson($"/api/card/cards/{card.Id}", Card(otherChart.MercadoPago.Id, "Robada"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Client.DeleteAsync($"/api/card/cards/{card.Id}")).StatusCode);

        await using var db = api.CreateDbContext();
        Assert.Equal("Visa", (await db.CreditCards.SingleAsync(c => c.Id == card.Id)).Name);
    }

    [Fact]
    public async Task Mcp_CreateCreditCard_InvalidPayment_ReturnsValidationError()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        using var scope = new McpToolScope(api, user.Id);

        var result = await CashflowEventTests.Tools(scope).CreateCreditCard("Visa", 25, 20, chart.FixedTerm.Id);

        Assert.StartsWith("Validation error:", Assert.IsType<string>(result));
        Assert.Empty(await ListAsync(user));
    }
}
