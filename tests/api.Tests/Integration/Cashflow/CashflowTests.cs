using System.Net;
using api.DTOs;
using api.Models.Enums;
using api.Tests.Integration.Accounting;
using api.Tests.Integration.Budget;
using api.Tests.Integration.Cards;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.Accounting.AccountingApi;
using static api.Tests.Integration.Cashflow.CashflowApi;

namespace api.Tests.Integration.Cashflow;

[Collection(ApiCollection.Name)]
public class CashflowTests(ApiFactory api)
{
    // A month in progress: 10,000 in Mercado Pago, groceries partly spent, utilities on the
    // 15th, a card due on the 20th and the bonus on the 18th.
    private async Task<(TestUser User, CashChart Chart)> ArrangeDecemberAsync()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        await user.CreateEntryAsync(Day(2026, 11, 20), Dr(chart.MercadoPago.Id, 10_000), Cr(chart.Capital.Id, 10_000));
        await user.CreateEntryAsync(Day(2026, 12, 3), Dr(chart.Groceries.Id, 1_000), Cr(chart.MercadoPago.Id, 1_000));
        // A transfer between two cash accounts doesn't change the cash available.
        await user.CreateEntryAsync(Day(2026, 12, 5), Dr(chart.Cash.Id, 500), Cr(chart.MercadoPago.Id, 500));
        // Money moved out of cash into an investment does.
        await user.CreateEntryAsync(Day(2026, 12, 6), Dr(chart.FixedTerm.Id, 0.5m), Cr(chart.MercadoPago.Id, 0.5m));
        await user.CreateEntryAsync(Day(2026, 12, 6), Dr(chart.MercadoPago.Id, 0.5m), Cr(chart.FixedTerm.Id, 0.5m));

        Assert.Equal(HttpStatusCode.OK, (await BudgetTests.UpsertAsync(user,
            BudgetTests.Item(chart.Groceries.Id, 2026, 12, 2_000),
            BudgetTests.Item(chart.Power.Id, 2026, 12, 400))).StatusCode);
        await user.SetExpectedDayAsync(chart.Power.Id, 15);

        await user.CreateCardAsync(Card(chart.MercadoPago.Id, dueDay: 20));
        await user.CreateItem(CardApi.Item(amount: 300m, year: 2026, month: 12));

        await user.CreateEventAsync(Event(chart.MercadoPago.Id, "2026-12-18", "Aguinaldo", 5_000m, counterpartAccountId: chart.Salary.Id));
        return (user, chart);
    }

    [Fact]
    public async Task Get_CurrentMonth_ProjectsBudgetsCardsAndEventsIntoNextMonth()
    {
        var (user, _) = await ArrangeDecemberAsync();
        await using var app = api.At(Dec9);

        var flow = await app.ClientFor(user).GetCashflowAsync(2026, 12);

        Assert.True(flow.HasCashAccounts);
        Assert.Equal(["Caja", "Mercado Pago"], flow.CashAccounts);
        Assert.Equal(new DateOnly(2026, 12, 9), flow.Today);
        Assert.Equal(new DateOnly(2026, 12, 1), flow.From);
        Assert.Equal(new DateOnly(2027, 1, 13), flow.To);
        Assert.Equal(44, flow.Days.Count);
        Assert.Empty(flow.Warnings);

        Assert.Equal(10_000m, flow.Days[0].Opening);
        Assert.Equal(9_000m, flow.CurrentBalance);
        var dec5 = flow.Days.Single(d => d.Date == new DateOnly(2026, 12, 5));
        Assert.Empty(dec5.Movements);
        Assert.Equal(2, flow.Days.Single(d => d.Date == new DateOnly(2026, 12, 6)).Movements.Count);

        Assert.Contains(flow.Days.Single(d => d.Date == new DateOnly(2026, 12, 15)).Movements,
            m => m.Kind == CashflowMovementKind.FixedBudget && m.Title == "Luz" && m.Amount == -400m);
        Assert.Contains(flow.Days.Single(d => d.Date == new DateOnly(2026, 12, 18)).Movements,
            m => m.Kind == CashflowMovementKind.Event && m.Amount == 5_000m);
        Assert.Contains(flow.Days.Single(d => d.Date == new DateOnly(2026, 12, 20)).Movements,
            m => m.Kind == CashflowMovementKind.Card && m.Title == "Vencimiento Visa" && m.Amount == -300m);
        var decemberVariable = flow.Days
            .Where(d => d.Date.Month == 12)
            .SelectMany(d => d.Movements)
            .Where(m => m.Kind == CashflowMovementKind.VariableBudget)
            .ToList();
        Assert.Equal(22, decemberVariable.Count);
        Assert.Equal(-1_000m, decemberVariable.Sum(m => m.Amount));

        // 9,000 - 400 + 5,000 - 300 - 1,000.
        Assert.Equal(12_300m, flow.MonthEndBalance);
        // The lowest point is the day before the bonus: 9,000 - 400 - 8 days of groceries.
        Assert.Equal(new DateOnly(2026, 12, 17), flow.FloorDate);
        Assert.Equal(8_236.36m, flow.FloorBalance);
        Assert.Equal(CashflowStatus.Ok, flow.Status);

        // January has no budget yet: December's groceries are assumed, 13 of its 31 days.
        var january = flow.Days.Where(d => d.Date.Year == 2027).SelectMany(d => d.Movements).ToList();
        Assert.All(january, m => Assert.True(m.Assumed));
        Assert.Equal(-838.71m, january.Sum(m => m.Amount));
    }

    [Fact]
    public async Task Get_CushionAboveTheFloor_ReturnsWarning()
    {
        var (user, _) = await ArrangeDecemberAsync();
        Assert.Equal(HttpStatusCode.OK, (await user.Client.PutJson("/api/cashflow/settings", new { cashCushion = 8_500m })).StatusCode);
        await using var app = api.At(Dec9);

        var flow = await app.ClientFor(user).GetCashflowAsync(2026, 12);

        Assert.Equal(8_500m, flow.CashCushion);
        Assert.Equal(CashflowStatus.Warning, flow.Status);
    }

    [Fact]
    public async Task Get_CardPaidThroughItsLiabilityAccount_IsNotProjected()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        await user.CreateEntryAsync(Day(2026, 11, 20), Dr(chart.MercadoPago.Id, 1_000), Cr(chart.Capital.Id, 1_000));
        await user.CreateCardAsync(Card(chart.MercadoPago.Id, dueDay: 20, liabilityAccountId: chart.Card.Id));
        await user.CreateItem(CardApi.Item(amount: 300m, year: 2026, month: 12));
        await using var app = api.At(Dec9);

        var before = await app.ClientFor(user).GetCashflowAsync(2026, 12);
        await user.CreateEntryAsync(Day(2026, 12, 7), Dr(chart.Card.Id, 300), Cr(chart.MercadoPago.Id, 300));
        var after = await app.ClientFor(user).GetCashflowAsync(2026, 12);

        Assert.Contains(before.Days.SelectMany(d => d.Movements), m => m.Kind == CashflowMovementKind.Card);
        Assert.DoesNotContain(after.Days.SelectMany(d => d.Movements), m => m.Kind == CashflowMovementKind.Card);
        Assert.Equal(700m, after.MonthEndBalance);
    }

    [Fact]
    public async Task Get_CardItemsOfABudgetedAccount_AreNotCountedTwice()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        await user.CreateEntryAsync(Day(2026, 11, 20), Dr(chart.MercadoPago.Id, 10_000), Cr(chart.Capital.Id, 10_000));
        Assert.Equal(HttpStatusCode.OK, (await BudgetTests.UpsertAsync(user,
            BudgetTests.Item(chart.Power.Id, 2026, 12, 400))).StatusCode);
        await user.SetExpectedDayAsync(chart.Power.Id, 15);
        await user.CreateCardAsync(Card(chart.MercadoPago.Id, dueDay: 20));
        await user.CreateItem(CardApi.Item(amount: 400m, year: 2026, month: 12, accountId: chart.Power.Id));
        // Someone else's share and an item without an account don't touch the budget.
        var person = await user.CreatePerson("Francisca");
        await user.CreateItem(CardApi.Item(amount: 50m, year: 2026, month: 12, accountId: chart.Power.Id, personId: person.Id));
        await user.CreateItem(CardApi.Item(amount: 30m, year: 2026, month: 12));
        await using var app = api.At(Dec9);

        var flow = await app.ClientFor(user).GetCashflowAsync(2026, 12);

        var movements = flow.Days.SelectMany(d => d.Movements).ToList();
        Assert.DoesNotContain(movements, m => m.Kind == CashflowMovementKind.FixedBudget);
        Assert.Equal(-480m, Assert.Single(movements, m => m.Kind == CashflowMovementKind.Card).Amount);
        Assert.Equal(9_520m, flow.MonthEndBalance);
    }

    [Fact]
    public async Task Get_CardItemsOfAnotherUser_DontTouchTheBudget()
    {
        var other = await api.CreateUserAsync();
        var otherChart = await other.CreateCashChartAsync();
        await other.CreateCardAsync(Card(otherChart.MercadoPago.Id, dueDay: 20));
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        Assert.Equal(HttpStatusCode.OK, (await BudgetTests.UpsertAsync(user,
            BudgetTests.Item(chart.Power.Id, 2026, 12, 400))).StatusCode);
        await user.SetExpectedDayAsync(chart.Power.Id, 15);
        // The other user's item points at this user's account id: it must not count.
        var response = await other.Client.PostJson("/api/card/items", CardApi.Item(amount: 400m, year: 2026, month: 12, accountId: chart.Power.Id));
        await using var app = api.At(Dec9);

        var flow = await app.ClientFor(user).GetCashflowAsync(2026, 12);

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(-400m, Assert.Single(flow.Days.SelectMany(d => d.Movements), m => m.Kind == CashflowMovementKind.FixedBudget).Amount);
    }

    [Fact]
    public async Task Get_RepeatingEvent_IsAssumedNextMonth()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        var salary = await user.CreateEventAsync(Event(chart.MercadoPago.Id, "2026-12-05", "Sueldo", 3_000m, counterpartAccountId: chart.Salary.Id, repeats: true));
        Assert.Equal(HttpStatusCode.OK, (await user.Client.PostJson($"/api/cashflow/events/{salary.Id}/confirm", new { })).StatusCode);
        await using var app = api.At(Dec9);

        var flow = await app.ClientFor(user).GetCashflowAsync(2026, 12);

        var dec5 = Assert.Single(flow.Days.Single(d => d.Date == new DateOnly(2026, 12, 5)).Movements);
        Assert.Equal(CashflowMovementKind.Entry, dec5.Kind);
        var jan5 = Assert.Single(flow.Days.Single(d => d.Date == new DateOnly(2027, 1, 5)).Movements);
        Assert.Equal(CashflowMovementKind.Event, jan5.Kind);
        Assert.True(jan5.Assumed);
        Assert.Equal(3_000m, jan5.Amount);
    }

    [Fact]
    public async Task Get_PastMonth_IsAllRealAndEndsAtMonthEnd()
    {
        var (user, _) = await ArrangeDecemberAsync();
        await using var app = api.At(Dec9);

        var flow = await app.ClientFor(user).GetCashflowAsync(2026, 11);

        Assert.Equal(new DateOnly(2026, 11, 30), flow.To);
        Assert.Equal(30, flow.Days.Count);
        Assert.All(flow.Days, d => Assert.False(d.Projected));
        Assert.Equal(10_000m, flow.CurrentBalance);
        Assert.Equal(10_000m, flow.MonthEndBalance);
        Assert.Equal(0m, flow.FloorBalance);
    }

    [Fact]
    public async Task Get_ArchivedCashAccount_IsNotListedButItsPastMovementsCount()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateCashChartAsync();
        await user.CreateEntryAsync(Day(2026, 11, 10), Dr(chart.Cash.Id, 500), Cr(chart.Capital.Id, 500));
        await user.CreateEntryAsync(Day(2026, 11, 20), Dr(chart.MercadoPago.Id, 500), Cr(chart.Cash.Id, 500));
        var archive = await user.Client.PostAsync($"/api/account/{chart.Cash.Id}/archive", null);
        Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        await using var app = api.At(Dec9);
        var client = app.ClientFor(user);

        var december = await client.GetCashflowAsync(2026, 12);
        var november = await client.GetCashflowAsync(2026, 11);

        Assert.Equal(["Mercado Pago"], december.CashAccounts);
        Assert.Equal(500m, december.CurrentBalance);
        Assert.Equal(["Mercado Pago"], november.CashAccounts);
        Assert.Equal(500m, november.Days.Single(d => d.Date == new DateOnly(2026, 11, 15)).Closing);
    }

    [Fact]
    public async Task Get_NextMonth_StartsFromDecembersProjectedClose()
    {
        var (user, _) = await ArrangeDecemberAsync();
        await using var app = api.At(Dec9);
        var client = app.ClientFor(user);

        var december = await client.GetCashflowAsync(2026, 12);
        var january = await client.GetCashflowAsync(2027, 1);

        Assert.Equal(new DateOnly(2027, 1, 1), january.From);
        Assert.Equal(new DateOnly(2027, 1, 31), january.To);
        Assert.Equal(31, january.Days.Count);
        Assert.All(january.Days, d => Assert.True(d.Projected));
        // It opens with what December is projected to close with, which is also its current balance.
        Assert.Equal(december.MonthEndBalance, january.Days[0].Opening);
        Assert.Equal(12_300m, january.CurrentBalance);

        // No January budget yet: December's are assumed. Groceries over the whole month,
        // utilities on the 15th.
        var movements = january.Days.SelectMany(d => d.Movements).ToList();
        Assert.All(movements, m => Assert.True(m.Assumed));
        Assert.Equal(31, movements.Count(m => m.Kind == CashflowMovementKind.VariableBudget));
        Assert.Equal(-2_000m, movements.Where(m => m.Kind == CashflowMovementKind.VariableBudget).Sum(m => m.Amount));
        Assert.Contains(january.Days.Single(d => d.Date == new DateOnly(2027, 1, 15)).Movements,
            m => m.Kind == CashflowMovementKind.FixedBudget && m.Title == "Luz" && m.Amount == -400m);

        // 12,300 - 2,000 - 400.
        Assert.Equal(9_900m, january.MonthEndBalance);
        Assert.Equal(new DateOnly(2027, 1, 31), january.FloorDate);
        Assert.Equal(9_900m, january.FloorBalance);
        Assert.Equal(CashflowStatus.Ok, january.Status);
    }

    [Fact]
    public async Task Get_NextMonth_UsesItsOwnBudgetAndEventsWhenLoaded()
    {
        var (user, chart) = await ArrangeDecemberAsync();
        Assert.Equal(HttpStatusCode.OK, (await BudgetTests.UpsertAsync(user, BudgetTests.Item(chart.Groceries.Id, 2027, 1, 3_100))).StatusCode);
        await user.CreateEventAsync(Event(chart.MercadoPago.Id, "2027-01-05", "Sueldo", 4_000m, counterpartAccountId: chart.Salary.Id));
        await using var app = api.At(Dec9);

        var january = await app.ClientFor(user).GetCashflowAsync(2027, 1);

        var movements = january.Days.SelectMany(d => d.Movements).ToList();
        Assert.All(movements, m => Assert.False(m.Assumed));
        Assert.DoesNotContain(movements, m => m.Kind == CashflowMovementKind.FixedBudget);
        Assert.Equal(-3_100m, movements.Where(m => m.Kind == CashflowMovementKind.VariableBudget).Sum(m => m.Amount));
        Assert.Equal(4_000m, Assert.Single(january.Days.Single(d => d.Date == new DateOnly(2027, 1, 5)).Movements, m => m.Kind == CashflowMovementKind.Event).Amount);
        // 12,300 - 3,100 + 4,000.
        Assert.Equal(13_200m, january.MonthEndBalance);
    }

    [Fact]
    public async Task Get_NextMonth_DoesNotIncludeAnotherUsersData()
    {
        await ArrangeDecemberAsync();
        var other = await api.CreateUserAsync();
        await other.CreateCashChartAsync();
        await using var app = api.At(Dec9);

        var january = await app.ClientFor(other).GetCashflowAsync(2027, 1);

        Assert.Equal(0m, january.CurrentBalance);
        Assert.Equal(0m, january.MonthEndBalance);
        Assert.Empty(january.Days.SelectMany(d => d.Movements));
        Assert.Empty(january.CardStatements);
    }

    [Theory]
    [InlineData(2027, 2)]
    [InlineData(2027, 12)]
    public async Task Get_MonthAfterNext_Returns400(int year, int month)
    {
        var user = await api.CreateUserAsync();
        await using var app = api.At(Dec9);

        var response = await app.ClientFor(user).GetAsync($"/api/cashflow?year={year}&month={month}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(2026, 0)]
    [InlineData(2026, 13)]
    [InlineData(1999, 12)]
    public async Task Get_InvalidPeriod_Returns400(int year, int month)
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.GetAsync($"/api/cashflow?year={year}&month={month}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Get_NoCashRubro_ReturnsEmptyFlowWithAWarning()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(Day(2026, 12, 2), Dr(chart.Cash.Id, 100), Cr(chart.Capital.Id, 100));
        await using var app = api.At(Dec9);

        var flow = await app.ClientFor(user).GetCashflowAsync(2026, 12);

        Assert.False(flow.HasCashAccounts);
        Assert.Single(flow.Warnings);
        Assert.Equal(0m, flow.CurrentBalance);
    }

    [Fact]
    public async Task Get_CardItemsWithoutACard_WarnsThatTheyAreNotProjected()
    {
        var user = await api.CreateUserAsync();
        await user.CreateCashChartAsync();
        await user.CreateItem(CardApi.Item(amount: 300m, year: 2026, month: 12));
        await using var app = api.At(Dec9);

        var flow = await app.ClientFor(user).GetCashflowAsync(2026, 12);

        Assert.Contains(flow.Warnings, w => w.Contains("ninguna tarjeta"));
    }

    [Fact]
    public async Task Get_OtherUsersData_IsNotCounted()
    {
        var (owner, _) = await ArrangeDecemberAsync();
        var other = await api.CreateUserAsync();
        await other.CreateCashChartAsync();
        await using var app = api.At(Dec9);

        var flow = await app.ClientFor(other).GetCashflowAsync(2026, 12);

        Assert.All(flow.Days, d => Assert.Empty(d.Movements));
        Assert.Equal(0m, flow.MonthEndBalance);
        Assert.NotEqual(0m, (await app.ClientFor(owner).GetCashflowAsync(2026, 12)).MonthEndBalance);
    }

    [Fact]
    public async Task Get_WithoutToken_Returns401()
    {
        var response = await api.CreateClient().GetAsync("/api/cashflow?year=2026&month=12");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ---- Settings ----

    [Theory]
    [InlineData(-1)]
    [InlineData(1.001)]
    [InlineData(1_000_000_000_000.01)]
    public async Task PutSettings_InvalidCushion_Returns400(decimal cushion)
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.PutJson("/api/cashflow/settings", new { cashCushion = cushion });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PutSettings_Null_RemovesTheCushion()
    {
        var user = await api.CreateUserAsync();
        await user.Client.PutJson("/api/cashflow/settings", new { cashCushion = 100m });

        await user.Client.PutJson("/api/cashflow/settings", new { cashCushion = (decimal?)null });

        await using var db = api.CreateDbContext();
        Assert.Null((await db.Users.FindAsync(user.Id))!.CashCushion);
    }

    [Fact]
    public async Task PutRubroCash_NonAssetRubro_Returns400()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync("Gastos", NatureType.Expense);

        var response = await user.Client.PutJson($"/api/account-group/{group.Id}/cash", new { isCash = true });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PutRubroCash_OtherUsersRubro_Returns404()
    {
        var owner = await api.CreateUserAsync();
        var other = await api.CreateUserAsync();
        var group = await owner.CreateGroupAsync("Disponibilidades", NatureType.Asset);

        var response = await other.Client.PutJson($"/api/account-group/{group.Id}/cash", new { isCash = true });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.False((await owner.GetGroupsAsync()).Single(g => g.Id == group.Id).IsCash);
    }

    [Fact]
    public async Task PutExpectedDay_Valid_IsSavedAndListed()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        await user.SetExpectedDayAsync(chart.Groceries.Id, 31);

        Assert.Equal(31, (await user.GetAccountsAsync()).Single(a => a.Id == chart.Groceries.Id).ExpectedDay);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(32)]
    public async Task PutExpectedDay_OutOfRange_Returns400(int day)
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await user.Client.PutJson($"/api/account/{chart.Groceries.Id}/expected-day", new { expectedDay = day });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PutExpectedDay_NonExpenseAccount_Returns400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();

        var response = await user.Client.PutJson($"/api/account/{chart.Cash.Id}/expected-day", new { expectedDay = 5 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PutExpectedDay_OtherUsersAccount_Returns404()
    {
        var owner = await api.CreateUserAsync();
        var other = await api.CreateUserAsync();
        var chart = await owner.CreateChartAsync();

        var response = await other.Client.PutJson($"/api/account/{chart.Groceries.Id}/expected-day", new { expectedDay = 5 });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
