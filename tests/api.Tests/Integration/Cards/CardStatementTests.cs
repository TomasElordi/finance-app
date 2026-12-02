using System.Net;
using api.Models.Enums;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.Cards.CardApi;

namespace api.Tests.Integration.Cards;

[Collection(ApiCollection.Name)]
public class CardStatementTests(ApiFactory api)
{
    [Fact]
    public async Task GetStatement_TotalsPerPerson_AreExpensesPlusTaxesMinusCredits()
    {
        var user = await api.CreateUserAsync();
        var ana = await user.CreatePerson("Ana");
        await user.CreateItem(Item(name: "Super", amount: 1000m));
        await user.CreateItem(Item(name: "IVA", amount: 210m, type: CardItemType.Tax));
        await user.CreateItem(Item(name: "Devolución", amount: 50m, type: CardItemType.Credit));
        await user.CreateItem(Item(name: "Ropa Ana", amount: 300.50m, personId: ana.Id));
        await user.CreateItem(Item(name: "Bonif Ana", amount: 0.50m, type: CardItemType.Credit, personId: ana.Id));

        var statement = await user.Statement(2026, 3);

        Assert.Equal(5, statement.Items.Count);
        Assert.Equal(2, statement.People.Count);
        // The user's own items come first.
        var own = statement.People[0];
        Assert.Null(own.PersonId);
        Assert.Equal("Yo", own.PersonName);
        Assert.Equal(1000m, own.Expenses);
        Assert.Equal(210m, own.Taxes);
        Assert.Equal(50m, own.Credits);
        Assert.Equal(1160m, own.Total);
        var anaTotal = statement.People[1];
        Assert.Equal(ana.Id, anaTotal.PersonId);
        Assert.Equal("Ana", anaTotal.PersonName);
        Assert.Equal(300m, anaTotal.Total);
        Assert.Equal(1460m, statement.Total);
        Assert.Equal(statement.People.Sum(p => p.Total), statement.Total);
    }

    [Fact]
    public async Task GetStatement_Empty_ReturnsZeroTotal()
    {
        var user = await api.CreateUserAsync();
        var statement = await user.Statement(2026, 3);
        Assert.Empty(statement.Items);
        Assert.Empty(statement.People);
        Assert.Equal(0m, statement.Total);
    }

    [Theory]
    [InlineData(2026, 0)]
    [InlineData(2026, 13)]
    [InlineData(1999, 6)]
    [InlineData(2101, 6)]
    public async Task GetStatement_InvalidPeriod_Returns400(int year, int month)
    {
        var user = await api.CreateUserAsync();
        var statement = await user.Client.GetAsync($"/api/card/statement?year={year}&month={month}");
        var upcoming = await user.Client.GetAsync($"/api/card/upcoming?year={year}&month={month}");
        Assert.Equal(HttpStatusCode.BadRequest, statement.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, upcoming.StatusCode);
    }

    [Fact]
    public async Task GetUpcoming_InstallmentsAfterMonth_AreGroupedByMonthAndPerson()
    {
        var user = await api.CreateUserAsync();
        var ana = await user.CreatePerson("Ana");
        // Jan..Jun, 100 per month.
        await user.CreateItem(Item(amount: 100m, year: 2026, month: 1, installments: 6));
        // Mar..May, 40 per month, charged to Ana.
        await user.CreateItem(Item(amount: 40m, year: 2026, month: 3, installments: 3, personId: ana.Id));
        // Not committed: single purchases in the month and recurring items.
        await user.CreateItem(Item(amount: 999m, year: 2026, month: 3));
        await user.CreateItem(Item(amount: 999m, year: 2026, month: 1, isRecurring: true));

        var upcoming = await user.Upcoming(2026, 3);

        Assert.Equal(
            [(2026, 4, 140m), (2026, 5, 140m), (2026, 6, 100m)],
            upcoming.Months.Select(m => (m.Year, m.Month, m.Amount)).ToList());
        Assert.Equal(380m, upcoming.Total);
        Assert.Equal(upcoming.Months.Sum(m => m.Amount), upcoming.Total);
        Assert.Equal(300m, upcoming.People.Single(p => p.PersonId == null).Total);
        Assert.Equal(80m, upcoming.People.Single(p => p.PersonId == ana.Id).Total);
    }

    [Fact]
    public async Task GetUpcoming_AcrossYearBoundary_ReportsCorrectYearAndMonth()
    {
        var user = await api.CreateUserAsync();
        await user.CreateItem(Item(amount: 10m, year: 2026, month: 11, installments: 4));

        var upcoming = await user.Upcoming(2026, 11);

        Assert.Equal(
            [(2026, 12), (2027, 1), (2027, 2)],
            upcoming.Months.Select(m => (m.Year, m.Month)).ToList());
        Assert.Equal(30m, upcoming.Total);
    }

    [Fact]
    public async Task GetUpcoming_LastInstallment_HasNothingLeft()
    {
        var user = await api.CreateUserAsync();
        await user.CreateItem(Item(year: 2026, month: 3, installments: 3, currentInstallment: 3));

        var upcoming = await user.Upcoming(2026, 3);

        Assert.Empty(upcoming.Months);
        Assert.Empty(upcoming.People);
        Assert.Equal(0m, upcoming.Total);
    }
}
