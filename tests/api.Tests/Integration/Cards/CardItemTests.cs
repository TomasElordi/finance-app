using System.Net;
using System.Text;
using api.DTOs;
using api.Models.Enums;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.Cards.CardApi;

namespace api.Tests.Integration.Cards;

[Collection(ApiCollection.Name)]
public class CardItemTests(ApiFactory api)
{
    // ---------- Create ----------

    [Fact]
    public async Task CreateItem_SinglePurchase_ShowsOnlyInThatMonth()
    {
        var user = await api.CreateUserAsync();

        var item = await user.CreateItem(Item(name: "  Supermercado  ", amount: 1234.56m, year: 2026, month: 3));

        Assert.Equal("Supermercado", item.Name);
        Assert.Equal(1234.56m, item.Amount);
        Assert.Equal(CardItemType.Expense, item.Type);
        Assert.Equal(1, item.InstallmentNumber);
        Assert.Equal(1, item.Installments);
        Assert.Equal((2026, 3), (item.StartYear, item.StartMonth));
        Assert.Null(item.PersonId);
        Assert.Equal("Yo", item.PersonName);

        var march = await user.Statement(2026, 3);
        Assert.Equal(item.Id, Assert.Single(march.Items).Id);
        Assert.Equal(1234.56m, march.Total);
        Assert.Empty((await user.Statement(2026, 2)).Items);
        Assert.Empty((await user.Statement(2026, 4)).Items);
    }

    [Fact]
    public async Task CreateItem_IsStoredForTheCaller()
    {
        var user = await api.CreateUserAsync();
        var item = await user.CreateItem(Item());

        await using var db = api.CreateDbContext();
        var stored = await db.CardItems.FindAsync(item.Id);
        Assert.NotNull(stored);
        Assert.Equal(user.Id, stored.UserId);
    }

    [Fact]
    public async Task CreateItem_WithOwnAccount_LinksAccountName()
    {
        var user = await api.CreateUserAsync();
        var account = await user.CreateAccount("Tarjeta Visa");

        var item = await user.CreateItem(Item(accountId: account.Id));

        Assert.Equal(account.Id, item.AccountId);
        Assert.Equal("Tarjeta Visa", item.AccountName);
    }

    // ---------- Validation ----------

    public static TheoryData<string, object> InvalidItems => new()
    {
        { "amount zero", Item(amount: 0m) },
        { "amount negative", Item(amount: -10m) },
        { "empty name", Item(name: "   ") },
        { "name too long", Item(name: new string('x', 201)) },
        { "month 0", Item(month: 0) },
        { "month 13", Item(month: 13) },
        { "year 1999", Item(year: 1999) },
        { "year 2101", Item(year: 2101) },
        { "zero installments", Item(installments: 0) },
        { "61 installments", Item(installments: 61) },
        { "current installment 0", Item(installments: 3, currentInstallment: 0) },
        { "current installment beyond total", Item(installments: 3, currentInstallment: 4) },
        { "tax in installments", Item(type: CardItemType.Tax, installments: 2) },
        { "credit in installments", Item(type: CardItemType.Credit, installments: 2) },
        { "recurring credit", Item(type: CardItemType.Credit, isRecurring: true) },
        { "recurring tax", Item(type: CardItemType.Tax, isRecurring: true) },
        { "recurring in installments", Item(isRecurring: true, installments: 3) },
        { "unknown person", Item(personId: Guid.NewGuid()) },
        { "unknown account", Item(accountId: Guid.NewGuid()) },
    };

    [Theory]
    [MemberData(nameof(InvalidItems))]
    public async Task CreateItem_InvalidRequest_Returns400(string scenario, object body)
    {
        var user = await api.CreateUserAsync();

        var response = await user.PostItem(body);

        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{scenario}: got {(int)response.StatusCode}");
        await using var db = api.CreateDbContext();
        Assert.False(db.CardItems.Any(i => i.UserId == user.Id), scenario);
    }

    [Fact]
    public async Task CreateItem_MaxInstallments_IsAccepted()
    {
        var user = await api.CreateUserAsync();
        var item = await user.CreateItem(Item(installments: 60, currentInstallment: 60));
        Assert.Equal(60, item.InstallmentNumber);
    }

    [Fact]
    public async Task CreateItem_NameOf200Chars_IsAccepted()
    {
        var user = await api.CreateUserAsync();
        var item = await user.CreateItem(Item(name: new string('x', 200)));
        Assert.Equal(200, item.Name.Length);
    }

    [Fact]
    public async Task CreateItem_AmountWithThreeDecimals_Returns400()
    {
        var user = await api.CreateUserAsync();
        var response = await user.PostItem(Item(amount: 10.555m));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateItem_DecimalMaxValue_Returns400()
    {
        var user = await api.CreateUserAsync();
        var response = await user.PostItem(Item(amount: decimal.MaxValue));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetStatement_AfterHugeItems_DoesNotFail()
    {
        var user = await api.CreateUserAsync();
        await user.PostItem(Item(name: "A", amount: decimal.MaxValue));
        await user.PostItem(Item(name: "B", amount: decimal.MaxValue));

        var response = await user.Client.GetAsync("/api/card/statement?year=2026&month=3");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetUpcoming_AfterHugeInstallmentPurchase_DoesNotFail()
    {
        var user = await api.CreateUserAsync();
        await user.PostItem(Item(amount: decimal.MaxValue, installments: 3));

        var response = await user.Client.GetAsync("/api/card/upcoming?year=2026&month=2");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task CreateItem_LargeButRepresentableAmount_NeverReturns500()
    {
        var user = await api.CreateUserAsync();

        var create = await user.PostItem(Item(amount: 1e20m));
        Assert.NotEqual(HttpStatusCode.InternalServerError, create.StatusCode);

        var statement = await user.Client.GetAsync("/api/card/statement?year=2026&month=3");
        Assert.Equal(HttpStatusCode.OK, statement.StatusCode);
    }

    [Fact]
    public async Task CreateItem_AmountOutOfDecimalRange_Returns400()
    {
        var user = await api.CreateUserAsync();
        var json = """{"name":"X","amount":1e30,"type":"Expense","year":2026,"month":3}""";

        var response = await user.Client.PostAsync("/api/card/items", new StringContent(json, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateItem_MissingRequiredFields_Returns400()
    {
        var user = await api.CreateUserAsync();
        var response = await user.Client.PostAsync("/api/card/items", new StringContent("{}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---------- Installments ----------

    [Fact]
    public async Task CreateItem_InstallmentsFromCurrentInstallment_DerivesStartAndEnd()
    {
        var user = await api.CreateUserAsync();

        // Loaded on the March statement as installment 3 of 6: Jan..Jun.
        var item = await user.CreateItem(Item(amount: 500m, year: 2026, month: 3, installments: 6, currentInstallment: 3));

        Assert.Equal((2026, 1), (item.StartYear, item.StartMonth));
        Assert.Equal(3, item.InstallmentNumber);
        Assert.Empty((await user.Statement(2025, 12)).Items);
        for (var month = 1; month <= 6; month++)
        {
            var statement = await user.Statement(2026, month);
            var line = Assert.Single(statement.Items);
            Assert.Equal(month, line.InstallmentNumber);
            Assert.Equal(6, line.Installments);
            // The amount is that of one installment, the same every month.
            Assert.Equal(500m, line.Amount);
            Assert.Equal(500m, statement.Total);
        }
        Assert.Empty((await user.Statement(2026, 7)).Items);
    }

    [Fact]
    public async Task CreateItem_InstallmentsAcrossYearBoundary_StartsPreviousYear()
    {
        var user = await api.CreateUserAsync();

        var item = await user.CreateItem(Item(year: 2026, month: 2, installments: 12, currentInstallment: 4));

        Assert.Equal((2025, 11), (item.StartYear, item.StartMonth));
        Assert.Equal(1, Assert.Single((await user.Statement(2025, 11)).Items).InstallmentNumber);
        Assert.Equal(12, Assert.Single((await user.Statement(2026, 10)).Items).InstallmentNumber);
        Assert.Empty((await user.Statement(2026, 11)).Items);
    }

    [Fact]
    public async Task CreateItem_SumOfAllInstallments_IsInstallmentAmountTimesCount()
    {
        var user = await api.CreateUserAsync();
        await user.CreateItem(Item(amount: 333.33m, year: 2026, month: 1, installments: 3));

        decimal total = 0m;
        for (var month = 1; month <= 12; month++)
            total += (await user.Statement(2026, month)).Total;

        Assert.Equal(999.99m, total);
    }

    // ---------- Recurring ----------

    [Fact]
    public async Task CreateItem_Recurring_ShowsEveryMonthFromStart()
    {
        var user = await api.CreateUserAsync();

        var item = await user.CreateItem(Item(name: "Netflix", amount: 9.99m, year: 2026, month: 3, isRecurring: true));

        Assert.True(item.IsRecurring);
        Assert.Empty((await user.Statement(2026, 2)).Items);
        Assert.Single((await user.Statement(2026, 3)).Items);
        Assert.Single((await user.Statement(2027, 3)).Items);
        Assert.Single((await user.Statement(2100, 12)).Items);
    }

    [Fact]
    public async Task UpdateItem_RecurringFromThisMonth_KeepsEarlierMonthsAndChangesLaterOnes()
    {
        var user = await api.CreateUserAsync();
        var item = await user.CreateItem(Item(name: "Spotify", amount: 10m, year: 2026, month: 1, isRecurring: true));

        var response = await user.Client.PutJson($"/api/card/items/{item.Id}",
            Item(name: "Spotify", amount: 15m, year: 2026, month: 4, isRecurring: true, fromThisMonth: true));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var next = await response.ReadData<CardItemResponseDto>();

        Assert.NotEqual(item.Id, next.Id);
        Assert.Equal(10m, Assert.Single((await user.Statement(2026, 3)).Items).Amount);
        Assert.Equal(15m, Assert.Single((await user.Statement(2026, 4)).Items).Amount);
        Assert.Equal(15m, Assert.Single((await user.Statement(2027, 1)).Items).Amount);
    }

    [Fact]
    public async Task UpdateItem_RecurringInEveryMonth_KeepsOriginalStart()
    {
        var user = await api.CreateUserAsync();
        var item = await user.CreateItem(Item(amount: 10m, year: 2026, month: 1, isRecurring: true));

        var response = await user.Client.PutJson($"/api/card/items/{item.Id}",
            Item(amount: 12m, year: 2026, month: 5, isRecurring: true));
        var updated = await response.ReadData<CardItemResponseDto>();

        Assert.Equal(item.Id, updated.Id);
        Assert.Equal((2026, 1), (updated.StartYear, updated.StartMonth));
        Assert.Equal(12m, Assert.Single((await user.Statement(2026, 1)).Items).Amount);
    }

    [Fact]
    public async Task DeleteItem_RecurringFromMonth_StopsChargingFromThatMonth()
    {
        var user = await api.CreateUserAsync();
        var item = await user.CreateItem(Item(year: 2026, month: 1, isRecurring: true));

        var response = await user.Client.DeleteAsync($"/api/card/items/{item.Id}?fromYear=2026&fromMonth=6");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Single((await user.Statement(2026, 5)).Items);
        Assert.Empty((await user.Statement(2026, 6)).Items);
        Assert.Empty((await user.Statement(2027, 1)).Items);
    }

    [Fact]
    public async Task DeleteItem_RecurringFromItsFirstMonth_DeletesIt()
    {
        var user = await api.CreateUserAsync();
        var item = await user.CreateItem(Item(year: 2026, month: 1, isRecurring: true));

        await user.Client.DeleteAsync($"/api/card/items/{item.Id}?fromYear=2026&fromMonth=1");

        await using var db = api.CreateDbContext();
        Assert.Null(await db.CardItems.FindAsync(item.Id));
    }

    [Fact]
    public async Task DeleteItem_RecurringWithInvalidFromPeriod_Returns400()
    {
        var user = await api.CreateUserAsync();
        var item = await user.CreateItem(Item(year: 2026, month: 1, isRecurring: true));

        var response = await user.Client.DeleteAsync($"/api/card/items/{item.Id}?fromYear=2026&fromMonth=13");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // A recurring item that already ended (cut from April on, so its last month is March).
    private async Task<CardItemResponseDto> EndedInMarchAsync(TestUser user)
    {
        var item = await user.CreateItem(Item(name: "Gimnasio", amount: 10m, year: 2026, month: 1, isRecurring: true));
        var cut = await user.Client.DeleteAsync($"/api/card/items/{item.Id}?fromYear=2026&fromMonth=4");
        Assert.Equal(HttpStatusCode.NoContent, cut.StatusCode);
        return item;
    }

    private async Task AssertEndsInMarchAsync(TestUser user, Guid itemId)
    {
        await using var db = api.CreateDbContext();
        var stored = await db.CardItems.FindAsync(itemId);
        Assert.Equal((2026, 3), (stored!.EndYear, stored.EndMonth));
        Assert.Equal(1, db.CardItems.Count(i => i.UserId == user.Id));
        Assert.Single((await user.Statement(2026, 3)).Items);
        Assert.Empty((await user.Statement(2026, 4)).Items);
        Assert.Empty((await user.Statement(2026, 8)).Items);
    }

    // Before the fix, setting the end to "the month before" moved it later (to July) and the
    // item was charged again from April to July.
    [Fact]
    public async Task DeleteItem_FromMonthAfterRecurringEnded_Returns400AndKeepsTheEnd()
    {
        var user = await api.CreateUserAsync();
        var item = await EndedInMarchAsync(user);

        var response = await user.Client.DeleteAsync($"/api/card/items/{item.Id}?fromYear=2026&fromMonth=8");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertEndsInMarchAsync(user, item.Id);
    }

    [Fact]
    public async Task UpdateItem_FromMonthAfterRecurringEnded_Returns400AndCreatesNothing()
    {
        var user = await api.CreateUserAsync();
        var item = await EndedInMarchAsync(user);

        var response = await user.Client.PutJson($"/api/card/items/{item.Id}",
            Item(name: "Gimnasio", amount: 20m, year: 2026, month: 8, isRecurring: true, fromThisMonth: true));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertEndsInMarchAsync(user, item.Id);
    }

    [Fact]
    public async Task DeleteItem_FromLastChargedMonthOfEndedRecurring_MovesTheEndEarlier()
    {
        var user = await api.CreateUserAsync();
        var item = await EndedInMarchAsync(user);

        var response = await user.Client.DeleteAsync($"/api/card/items/{item.Id}?fromYear=2026&fromMonth=3");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Single((await user.Statement(2026, 2)).Items);
        Assert.Empty((await user.Statement(2026, 3)).Items);
        Assert.Empty((await user.Statement(2026, 4)).Items);
    }

    [Fact]
    public async Task UpdateItem_FromLastChargedMonthOfEndedRecurring_KeepsTheOriginalEnd()
    {
        var user = await api.CreateUserAsync();
        var item = await EndedInMarchAsync(user);

        var response = await user.Client.PutJson($"/api/card/items/{item.Id}",
            Item(name: "Gimnasio", amount: 20m, year: 2026, month: 3, isRecurring: true, fromThisMonth: true));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(10m, Assert.Single((await user.Statement(2026, 2)).Items).Amount);
        Assert.Equal(20m, Assert.Single((await user.Statement(2026, 3)).Items).Amount);
        Assert.Empty((await user.Statement(2026, 4)).Items);
    }

    [Fact]
    public async Task DeleteItem_FromMonthOfEndedRecurring_IsIsolatedBetweenUsers()
    {
        var owner = await api.CreateUserAsync();
        var other = await api.CreateUserAsync();
        var item = await EndedInMarchAsync(owner);

        var response = await other.Client.DeleteAsync($"/api/card/items/{item.Id}?fromYear=2026&fromMonth=2");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await AssertEndsInMarchAsync(owner, item.Id);
    }

    // ---------- Update / delete ----------

    [Fact]
    public async Task UpdateItem_ChangesFieldsAndInstallments()
    {
        var user = await api.CreateUserAsync();
        var item = await user.CreateItem(Item(amount: 100m, year: 2026, month: 3));

        var response = await user.Client.PutJson($"/api/card/items/{item.Id}",
            Item(name: "Heladera", amount: 250m, year: 2026, month: 3, installments: 12, currentInstallment: 2));
        var updated = await response.ReadData<CardItemResponseDto>();

        Assert.Equal("Heladera", updated.Name);
        Assert.Equal(250m, updated.Amount);
        Assert.Equal(12, updated.Installments);
        Assert.Equal(2, updated.InstallmentNumber);
        Assert.Equal((2026, 2), (updated.StartYear, updated.StartMonth));
    }

    [Fact]
    public async Task UpdateItem_InvalidAmount_Returns400AndKeepsItem()
    {
        var user = await api.CreateUserAsync();
        var item = await user.CreateItem(Item(amount: 100m));

        var response = await user.Client.PutJson($"/api/card/items/{item.Id}", Item(amount: -1m));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(100m, Assert.Single((await user.Statement(2026, 3)).Items).Amount);
    }

    [Fact]
    public async Task UpdateItem_Unknown_Returns404()
    {
        var user = await api.CreateUserAsync();
        var response = await user.Client.PutJson($"/api/card/items/{Guid.NewGuid()}", Item());
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task DeleteItem_Installments_RemovesEveryMonth()
    {
        var user = await api.CreateUserAsync();
        var item = await user.CreateItem(Item(installments: 3));

        var response = await user.Client.DeleteAsync($"/api/card/items/{item.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty((await user.Statement(2026, 4)).Items);
    }

    [Fact]
    public async Task DeleteItem_Unknown_Returns404()
    {
        var user = await api.CreateUserAsync();
        var response = await user.Client.DeleteAsync($"/api/card/items/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---------- Authentication ----------

    [Theory]
    [InlineData("GET", "/api/card/statement?year=2026&month=3")]
    [InlineData("GET", "/api/card/upcoming?year=2026&month=3")]
    [InlineData("GET", "/api/card/people")]
    [InlineData("POST", "/api/card/items")]
    [InlineData("POST", "/api/card/people")]
    [InlineData("DELETE", "/api/card/items/00000000-0000-0000-0000-000000000001")]
    public async Task CardEndpoints_WithoutToken_Return401(string method, string url)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), url)
        {
            Content = method == "POST" ? new StringContent("{}", Encoding.UTF8, "application/json") : null
        };
        var response = await api.CreateClient().SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
