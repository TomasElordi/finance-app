using System.Net;
using System.Text;
using api.DTOs;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.SharedExpenses.SharedApi;

namespace api.Tests.Integration.SharedExpenses;

[Collection(ApiCollection.Name)]
public class SharedExpenseTests(ApiFactory api)
{
    // ---------- Create ----------

    [Fact]
    public async Task CreateExpense_ValidSplit_IsStoredAndShownInPeriod()
    {
        var (group, users) = await GroupWith(api, 2);
        var (a, b) = (users[0], users[1]);
        var category = group.Categories.First(c => c.Name == "Supermercado");

        var expense = await b.CreateExpense(group.Id,
            Expense(150.50m, a.Id, Day, category.Id, "  Coto  ", (a.Id, 100m), (b.Id, 50.50m)));

        Assert.Equal("Coto", expense.Description);
        Assert.Equal(150.50m, expense.Total);
        Assert.Equal(a.Id, expense.PaidByUserId);
        Assert.Equal("Supermercado", expense.CategoryName);
        Assert.Equal(150.50m, expense.Splits.Sum(s => s.Amount));

        var period = await a.Period(group.Id, 2026, 3);
        Assert.Equal(expense.Id, Assert.Single(period.Expenses).Id);
        Assert.Equal(150.50m, period.Total);
        Assert.Equal(100m, period.Shares.Single(s => s.Id == a.Id).Amount);
        Assert.Equal(50.50m, period.Shares.Single(s => s.Id == b.Id).Amount);
        Assert.Equal(150.50m, Assert.Single(period.ByCategory).Amount);
        Assert.Empty((await a.Period(group.Id, 2026, 4)).Expenses);
    }

    [Fact]
    public async Task CreateExpense_StoresWhoCreatedIt()
    {
        var (group, users) = await GroupWith(api, 2);
        var expense = await users[1].CreateExpense(group.Id, Expense(10m, users[0].Id, (users[0].Id, 10m)));

        await using var db = api.CreateDbContext();
        Assert.Equal(users[1].Id, (await db.SharedExpenses.FindAsync(expense.Id))!.CreatedByUserId);
    }

    [Fact]
    public async Task CreateExpense_ZeroSplitsAreDropped()
    {
        var (group, users) = await GroupWith(api, 2);

        var expense = await users[0].CreateExpense(group.Id,
            Expense(10m, users[0].Id, (users[0].Id, 10m), (users[1].Id, 0m)));

        Assert.Equal(users[0].Id, Assert.Single(expense.Splits).UserId);
    }

    // ---------- Validation ----------

    public enum Invalid
    {
        ZeroTotal, NegativeTotal, ThreeDecimalTotal, EmptyDescription, LongDescription,
        SplitsBelowTotal, SplitsAboveTotal, NoSplits, OnlyZeroSplits, NegativeSplit,
        ThreeDecimalSplit, DuplicateMember, PayerNotMember, SplitForOutsider,
        SplitForOtherGroupsMember, CategoryOfOtherGroup, UnknownCategory,
    }

    public static TheoryData<Invalid> InvalidScenarios => new(Enum.GetValues<Invalid>());

    [Theory]
    [MemberData(nameof(InvalidScenarios))]
    public async Task CreateExpense_InvalidRequest_Returns400AndStoresNothing(Invalid scenario)
    {
        var (group, users) = await GroupWith(api, 2);
        var (a, b) = (users[0], users[1]);
        var outsider = await api.CreateUserAsync();
        var other = await outsider.CreateGroup("Ajeno");

        var body = scenario switch
        {
            Invalid.ZeroTotal => Expense(0m, a.Id, (a.Id, 0m)),
            Invalid.NegativeTotal => Expense(-10m, a.Id, (a.Id, -10m)),
            Invalid.ThreeDecimalTotal => Expense(10.005m, a.Id, (a.Id, 10.005m)),
            Invalid.EmptyDescription => Expense(10m, a.Id, Day, null, "  ", (a.Id, 10m)),
            Invalid.LongDescription => Expense(10m, a.Id, Day, null, new string('d', 201), (a.Id, 10m)),
            Invalid.SplitsBelowTotal => Expense(100m, a.Id, (a.Id, 50m), (b.Id, 49.99m)),
            Invalid.SplitsAboveTotal => Expense(100m, a.Id, (a.Id, 50m), (b.Id, 50.01m)),
            Invalid.NoSplits => Expense(10m, a.Id),
            Invalid.OnlyZeroSplits => Expense(10m, a.Id, (a.Id, 0m), (b.Id, 0m)),
            Invalid.NegativeSplit => Expense(10m, a.Id, (a.Id, 20m), (b.Id, -10m)),
            Invalid.ThreeDecimalSplit => Expense(10m, a.Id, (a.Id, 5.005m), (b.Id, 4.995m)),
            Invalid.DuplicateMember => Expense(10m, a.Id, (a.Id, 5m), (a.Id, 5m)),
            Invalid.PayerNotMember => Expense(10m, outsider.Id, (a.Id, 10m)),
            Invalid.SplitForOutsider => Expense(10m, a.Id, (a.Id, 5m), (Guid.NewGuid(), 5m)),
            Invalid.SplitForOtherGroupsMember => Expense(10m, a.Id, (a.Id, 5m), (outsider.Id, 5m)),
            Invalid.CategoryOfOtherGroup => Expense(10m, a.Id, Day, other.Categories[0].Id, "X", (a.Id, 10m)),
            Invalid.UnknownCategory => Expense(10m, a.Id, Day, Guid.NewGuid(), "X", (a.Id, 10m)),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        };

        var response = await a.PostExpense(group.Id, body);

        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{scenario}: got {(int)response.StatusCode}");
        Assert.Empty((await a.Period(group.Id, 2026, 3)).Expenses);
    }

    [Fact]
    public async Task CreateExpense_AmountOutOfDecimalRange_Returns400()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroup();
        var json = $$"""
            {"date":"2026-03-10","description":"X","total":1e30,"paidByUserId":"{{user.Id}}",
             "splits":[{"userId":"{{user.Id}}","amount":1e30}]}
            """;

        var response = await user.Client.PostAsync($"/api/shared-groups/{group.Id}/expenses",
            new StringContent(json, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---------- Huge amounts ----------

    [Fact]
    public async Task CreateExpense_LargeButRepresentableTotal_NeverReturns500()
    {
        var (group, users) = await GroupWith(api, 2);
        var (a, b) = (users[0], users[1]);

        var response = await a.PostExpense(group.Id, Expense(1e20m, a.Id, (a.Id, 5e19m), (b.Id, 5e19m)));
        Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode);

        var detail = await b.Client.GetAsync($"/api/shared-groups/{group.Id}");
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        AssertConsistent(await detail.ReadData<SharedGroupDetailDto>());
    }

    [Fact(Skip = "BUG: splits whose sum exceeds decimal range throw OverflowException in splits.Sum -> 500 instead of 400 (SharedGroupService.ValidateExpenseAsync)")]
    public async Task CreateExpense_SplitsOverflowingDecimal_Returns400()
    {
        var (group, users) = await GroupWith(api, 2);
        var (a, b) = (users[0], users[1]);

        var response = await a.PostExpense(group.Id,
            Expense(decimal.MaxValue, a.Id, (a.Id, decimal.MaxValue), (b.Id, decimal.MaxValue)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact(Skip = "BUG: no upper bound on shared expense totals; decimal.MaxValue is accepted (SharedGroupService.ValidateExpenseAsync)")]
    public async Task CreateExpense_DecimalMaxValue_Returns400()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroup();

        var response = await user.PostExpense(group.Id, Expense(decimal.MaxValue, user.Id, (user.Id, decimal.MaxValue)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact(Skip = "BUG: one member loading huge expenses makes the per-user SUM in ComputeBalancesAsync exceed decimal range, so GET group / list groups return 500 for every member (SharedGroupService.ComputeBalancesAsync)")]
    public async Task HugeExpensesFromOneMember_DoNotBreakTheGroupForOthers()
    {
        var (group, users) = await GroupWith(api, 2);
        var (attacker, victim) = (users[0], users[1]);
        await victim.CreateExpense(group.Id, Expense(100m, victim.Id, (victim.Id, 50m), (attacker.Id, 50m)));

        await attacker.PostExpense(group.Id, Expense(decimal.MaxValue, attacker.Id, (attacker.Id, decimal.MaxValue)));
        await attacker.PostExpense(group.Id, Expense(decimal.MaxValue, attacker.Id, (attacker.Id, decimal.MaxValue)));

        var detail = await victim.Client.GetAsync($"/api/shared-groups/{group.Id}");
        var list = await victim.Client.GetAsync("/api/shared-groups");
        var period = await victim.Client.GetAsync($"/api/shared-groups/{group.Id}/period?year=2026&month=3");
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(HttpStatusCode.OK, period.StatusCode);
        var g = await detail.ReadData<SharedGroupDetailDto>();
        Assert.Equal(50m, g.BalanceOf(victim.Id));
        AssertConsistent(g);
    }

    // ---------- Update / delete ----------

    [Fact]
    public async Task UpdateExpense_ReplacesFieldsAndSplits()
    {
        var (group, users) = await GroupWith(api, 2);
        var (a, b) = (users[0], users[1]);
        var expense = await a.CreateExpense(group.Id, Expense(100m, a.Id, (a.Id, 50m), (b.Id, 50m)));

        var response = await a.Client.PutJson($"/api/shared-groups/{group.Id}/expenses/{expense.Id}",
            Expense(80m, b.Id, new DateOnly(2026, 4, 1), null, "Editado", (a.Id, 80m)));
        var updated = await response.ReadData<SharedExpenseDto>();

        Assert.Equal("Editado", updated.Description);
        Assert.Equal(80m, updated.Total);
        Assert.Equal(b.Id, updated.PaidByUserId);
        Assert.Equal(a.Id, Assert.Single(updated.Splits).UserId);
        var g = await a.GetGroup(group.Id);
        Assert.Equal(-80m, g.BalanceOf(a.Id));
        Assert.Equal(80m, g.BalanceOf(b.Id));
        Assert.Empty((await a.Period(group.Id, 2026, 3)).Expenses);
        Assert.Single((await a.Period(group.Id, 2026, 4)).Expenses);
    }

    // Every member sees and edits everything in the group (SharedGroup model), so a
    // member editing an expense somebody else created is allowed by design.
    [Fact]
    public async Task UpdateExpense_CreatedByAnotherMember_IsAllowed()
    {
        var (group, users) = await GroupWith(api, 2);
        var expense = await users[0].CreateExpense(group.Id, Expense(10m, users[0].Id, (users[0].Id, 10m)));

        var response = await users[1].Client.PutJson($"/api/shared-groups/{group.Id}/expenses/{expense.Id}",
            Expense(12m, users[0].Id, (users[0].Id, 12m)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task UpdateExpense_SplitsNotMatchingTotal_Returns400AndKeepsExpense()
    {
        var (group, users) = await GroupWith(api, 2);
        var expense = await users[0].CreateExpense(group.Id, Expense(10m, users[0].Id, (users[0].Id, 10m)));

        var response = await users[0].Client.PutJson($"/api/shared-groups/{group.Id}/expenses/{expense.Id}",
            Expense(12m, users[0].Id, (users[0].Id, 10m)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(10m, Assert.Single((await users[0].Period(group.Id, 2026, 3)).Expenses).Total);
    }

    [Fact]
    public async Task UpdateExpense_KeepingFormerMemberUnchanged_IsAllowed()
    {
        var (group, users) = await GroupWith(api, 2);
        var (a, b) = (users[0], users[1]);
        var expense = await a.CreateExpense(group.Id, Expense(100m, a.Id, (a.Id, 50m), (b.Id, 50m)));
        await b.CreateSettlement(group.Id, Settlement(b.Id, a.Id, 50m));
        await b.Client.DeleteAsync($"/api/shared-groups/{group.Id}/members/me");

        var response = await a.Client.PutJson($"/api/shared-groups/{group.Id}/expenses/{expense.Id}",
            Expense(100m, a.Id, Day, null, "Renombrado", (a.Id, 50m), (b.Id, 50m)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task UpdateExpense_Unknown_Returns404()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroup();
        var response = await user.Client.PutJson($"/api/shared-groups/{group.Id}/expenses/{Guid.NewGuid()}",
            Expense(10m, user.Id, (user.Id, 10m)));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task DeleteExpense_RemovesItAndRestoresBalances()
    {
        var (group, users) = await GroupWith(api, 2);
        var expense = await users[0].CreateExpense(group.Id,
            Expense(100m, users[0].Id, (users[0].Id, 50m), (users[1].Id, 50m)));

        var response = await users[1].Client.DeleteAsync($"/api/shared-groups/{group.Id}/expenses/{expense.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var g = await users[0].GetGroup(group.Id);
        Assert.All(g.Members, m => Assert.Equal(0m, m.Balance));
        Assert.Empty(g.Debts);
        var again = await users[1].Client.DeleteAsync($"/api/shared-groups/{group.Id}/expenses/{expense.Id}");
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
    }

    // ---------- Period / trend ----------

    [Fact]
    public async Task GetPeriod_GroupsByCategoryIncludingUncategorized()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroup();
        var super = group.Categories.First(c => c.Name == "Supermercado");
        await user.CreateExpense(group.Id, Expense(30m, user.Id, Day, super.Id, "A", (user.Id, 30m)));
        await user.CreateExpense(group.Id, Expense(20m, user.Id, Day, super.Id, "B", (user.Id, 20m)));
        await user.CreateExpense(group.Id, Expense(5m, user.Id, Day, null, "C", (user.Id, 5m)));
        // Edges of the month.
        await user.CreateExpense(group.Id, Expense(1m, user.Id, new DateOnly(2026, 3, 1), null, "First", (user.Id, 1m)));
        await user.CreateExpense(group.Id, Expense(1m, user.Id, new DateOnly(2026, 3, 31), null, "Last", (user.Id, 1m)));
        await user.CreateExpense(group.Id, Expense(1000m, user.Id, new DateOnly(2026, 4, 1), null, "Next", (user.Id, 1000m)));

        var period = await user.Period(group.Id, 2026, 3);

        Assert.Equal(5, period.Expenses.Count);
        Assert.Equal(57m, period.Total);
        Assert.Equal(50m, period.ByCategory.Single(c => c.Id == super.Id).Amount);
        Assert.Equal(7m, period.ByCategory.Single(c => c.Id == null).Amount);
        Assert.Equal(period.Total, period.ByCategory.Sum(c => c.Amount));
        Assert.Equal(period.Total, period.Shares.Sum(s => s.Amount));
    }

    [Theory]
    [InlineData(2026, 0)]
    [InlineData(2026, 13)]
    [InlineData(1999, 1)]
    public async Task GetPeriod_InvalidPeriod_Returns400(int year, int month)
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroup();
        var response = await user.Client.GetAsync($"/api/shared-groups/{group.Id}/period?year={year}&month={month}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetTrend_ReturnsEveryMonthIncludingEmptyOnes()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroup();
        await user.CreateExpense(group.Id, Expense(10m, user.Id, new DateOnly(2025, 12, 5), null, "Dic", (user.Id, 10m)));
        await user.CreateExpense(group.Id, Expense(20m, user.Id, new DateOnly(2026, 2, 5), null, "Feb", (user.Id, 20m)));
        await user.CreateExpense(group.Id, Expense(99m, user.Id, new DateOnly(2026, 4, 5), null, "Abr", (user.Id, 99m)));

        var response = await user.Client.GetAsync($"/api/shared-groups/{group.Id}/trend?year=2026&month=3&months=4");
        var trend = await response.ReadData<List<MonthlyAmountDto>>();

        Assert.Equal(
            [(2025, 12, 10m), (2026, 1, 0m), (2026, 2, 20m), (2026, 3, 0m)],
            trend.Select(t => (t.Year, t.Month, t.Amount)).ToList());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(37)]
    public async Task GetTrend_InvalidMonthCount_Returns400(int months)
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroup();
        var response = await user.Client.GetAsync($"/api/shared-groups/{group.Id}/trend?year=2026&month=3&months={months}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
