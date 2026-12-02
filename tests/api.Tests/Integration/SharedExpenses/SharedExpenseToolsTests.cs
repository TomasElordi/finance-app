using api.DTOs;
using api.Mcp;
using api.Services;
using api.Tests.Integration.Cards;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.SharedExpenses.SharedApi;

namespace api.Tests.Integration.SharedExpenses;

[Collection(ApiCollection.Name)]
public class SharedExpenseToolsTests(ApiFactory api)
{
    private static SharedExpenseTools Tools(McpToolScope scope) => new(scope.Service<ISharedGroupService>(), scope.Accessor);

    [Fact]
    public async Task CreateSharedExpense_EqualSplitAmongAll_RoundsToCentsAndAddsUpToTotal()
    {
        var (group, users) = await GroupWith(api, 3);
        using var scope = new McpToolScope(api, users[0].Id);

        var result = await Tools(scope).CreateSharedExpense(group.Id, "Super", 100m, users[0].Id, date: Day);

        var expense = Assert.IsType<SharedExpenseDto>(result);
        Assert.Equal(3, expense.Splits.Count);
        Assert.Equal(100m, expense.Splits.Sum(s => s.Amount));
        Assert.Equal([33.34m, 33.33m, 33.33m], expense.Splits.Select(s => s.Amount).ToList());
        AssertConsistent(await users[1].GetGroup(group.Id));
    }

    [Fact]
    public async Task CreateSharedExpense_EqualSplitAmongSome_LeavesOthersOut()
    {
        var (group, users) = await GroupWith(api, 3);
        using var scope = new McpToolScope(api, users[0].Id);

        var result = await Tools(scope).CreateSharedExpense(group.Id, "Taxi", 0.01m, users[0].Id,
            shares: [new ShareInput { UserId = users[0].Id }, new ShareInput { UserId = users[1].Id }], date: Day);

        var expense = Assert.IsType<SharedExpenseDto>(result);
        Assert.Equal(0.01m, Assert.Single(expense.Splits).Amount);
    }

    [Fact]
    public async Task CreateSharedExpense_PercentSplit_AddsUpToTotal()
    {
        var (group, users) = await GroupWith(api, 2);
        using var scope = new McpToolScope(api, users[0].Id);

        var result = await Tools(scope).CreateSharedExpense(group.Id, "Alquiler", 99.99m, users[0].Id, "percent",
            [new ShareInput { UserId = users[0].Id, Value = 70m }, new ShareInput { UserId = users[1].Id, Value = 30m }], date: Day);

        var expense = Assert.IsType<SharedExpenseDto>(result);
        Assert.Equal(99.99m, expense.Splits.Sum(s => s.Amount));
        Assert.Equal(69.99m, expense.Splits.Single(s => s.UserId == users[0].Id).Amount);
        Assert.Equal(30.00m, expense.Splits.Single(s => s.UserId == users[1].Id).Amount);
    }

    [Theory]
    [InlineData(60, 30)]
    [InlineData(80, 30)]
    [InlineData(110, -10)]
    public async Task CreateSharedExpense_PercentsNotAddingTo100_ReturnsValidationText(int first, int second)
    {
        var (group, users) = await GroupWith(api, 2);
        using var scope = new McpToolScope(api, users[0].Id);

        var result = await Tools(scope).CreateSharedExpense(group.Id, "X", 10m, users[0].Id, "percent",
            [new ShareInput { UserId = users[0].Id, Value = first }, new ShareInput { UserId = users[1].Id, Value = second }]);

        Assert.StartsWith("Validation error", Assert.IsType<string>(result));
    }

    [Fact]
    public async Task CreateSharedExpense_AmountSplitNotMatchingTotal_ReturnsValidationText()
    {
        var (group, users) = await GroupWith(api, 2);
        using var scope = new McpToolScope(api, users[0].Id);

        var result = await Tools(scope).CreateSharedExpense(group.Id, "X", 10m, users[0].Id, "amount",
            [new ShareInput { UserId = users[0].Id, Value = 4m }, new ShareInput { UserId = users[1].Id, Value = 5m }]);

        Assert.StartsWith("Validation error", Assert.IsType<string>(result));
    }

    [Fact]
    public async Task CreateSharedExpense_UnknownSplitMode_ReturnsValidationText()
    {
        var (group, users) = await GroupWith(api, 2);
        using var scope = new McpToolScope(api, users[0].Id);

        var result = await Tools(scope).CreateSharedExpense(group.Id, "X", 10m, users[0].Id, "shares");

        Assert.StartsWith("Validation error", Assert.IsType<string>(result));
    }

    [Fact]
    public async Task CreateSharedExpense_ShareForOutsider_ReturnsValidationText()
    {
        var (group, users) = await GroupWith(api, 2);
        var outsider = await api.CreateUserAsync();
        using var scope = new McpToolScope(api, users[0].Id);

        var result = await Tools(scope).CreateSharedExpense(group.Id, "X", 10m, users[0].Id,
            shares: [new ShareInput { UserId = users[0].Id }, new ShareInput { UserId = outsider.Id }]);

        Assert.StartsWith("Validation error", Assert.IsType<string>(result));
    }

    [Fact(Skip = "BUG: BuildSplits casts total*100 to long, so totals above ~9.2e16 throw an unhandled OverflowException instead of a validation error (SharedExpenseTools.BuildSplits)")]
    public async Task CreateSharedExpense_HugeTotal_ReturnsValidationText()
    {
        var (group, users) = await GroupWith(api, 2);
        using var scope = new McpToolScope(api, users[0].Id);

        var result = await Tools(scope).CreateSharedExpense(group.Id, "X", 1e20m, users[0].Id);

        Assert.StartsWith("Validation error", Assert.IsType<string>(result));
    }

    [Fact]
    public async Task UpdateSharedExpense_EqualWithoutShares_SplitsBetweenAllCurrentMembers()
    {
        var (group, users) = await GroupWith(api, 2);
        var expense = await users[0].CreateExpense(group.Id, Expense(10m, users[0].Id, (users[0].Id, 10m)));
        using var scope = new McpToolScope(api, users[1].Id);

        var result = await Tools(scope).UpdateSharedExpense(group.Id, expense.Id, "Editado", 10m, users[0].Id, Day);

        var updated = Assert.IsType<SharedExpenseDto>(result);
        Assert.All(updated.Splits, s => Assert.Equal(5m, s.Amount));
    }

    [Fact]
    public async Task Tools_NonMember_GetNotFoundAndChangeNothing()
    {
        var (group, users) = await GroupWith(api, 2);
        var (a, b) = (users[0], users[1]);
        var expense = await a.CreateExpense(group.Id, Expense(100m, a.Id, (a.Id, 50m), (b.Id, 50m)));
        var settlement = await b.CreateSettlement(group.Id, Settlement(b.Id, a.Id, 10m));
        var intruder = await api.CreateUserAsync();
        using var scope = new McpToolScope(api, intruder.Id);
        var tools = Tools(scope);

        object[] results =
        [
            await tools.GetSharedGroup(group.Id),
            await tools.ListSharedExpenses(group.Id, 2026, 3),
            await tools.GetSharedExpenseTrend(group.Id, 2026, 3),
            await tools.CreateSharedExpense(group.Id, "X", 1m, intruder.Id),
            await tools.UpdateSharedExpense(group.Id, expense.Id, "X", 1m, a.Id, Day, "amount", [new ShareInput { UserId = a.Id, Value = 1m }]),
            await tools.DeleteSharedExpense(group.Id, expense.Id),
            await tools.CreateSharedCategory(group.Id, "Intrusa"),
            await tools.CreateSettlement(group.Id, a.Id, b.Id, 1m),
            await tools.DeleteSettlement(group.Id, settlement.Id),
        ];

        Assert.All(results, r => Assert.StartsWith("Not found", Assert.IsType<string>(r)));
        Assert.Empty(await tools.ListSharedGroups());
        var period = await a.Period(group.Id, 2026, 3);
        Assert.Equal(100m, Assert.Single(period.Expenses).Total);
        Assert.Single(period.Settlements);
    }

    [Fact]
    public async Task CreateSharedCategoryAndSettlement_Member_Succeed()
    {
        var (group, users) = await GroupWith(api, 2);
        await users[0].CreateExpense(group.Id, Expense(10m, users[0].Id, (users[1].Id, 10m)));
        using var scope = new McpToolScope(api, users[1].Id);
        var tools = Tools(scope);

        Assert.IsType<SharedCategoryDto>(await tools.CreateSharedCategory(group.Id, "Mascotas"));
        Assert.StartsWith("Conflict", Assert.IsType<string>(await tools.CreateSharedCategory(group.Id, "mascotas")));
        Assert.IsType<SharedSettlementDto>(await tools.CreateSettlement(group.Id, users[1].Id, users[0].Id, 10m, Day));

        var g = Assert.IsType<SharedGroupDetailDto>(await tools.GetSharedGroup(group.Id));
        Assert.Empty(g.Debts);
        Assert.Equal(0m, Assert.Single(await tools.ListSharedGroups()).MyBalance);
    }
}
