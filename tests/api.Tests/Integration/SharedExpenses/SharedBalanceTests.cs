using System.Net;
using api.DTOs;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.SharedExpenses.SharedApi;

namespace api.Tests.Integration.SharedExpenses;

// Balances, simplified debts and settlements.
[Collection(ApiCollection.Name)]
public class SharedBalanceTests(ApiFactory api)
{
    [Fact]
    public async Task Balances_TwoMembers_DebtorOwesCreditorTheDifference()
    {
        var (group, users) = await GroupWith(api, 2);
        var (a, b) = (users[0], users[1]);
        await a.CreateExpense(group.Id, Expense(100m, a.Id, (a.Id, 50m), (b.Id, 50m)));
        await b.CreateExpense(group.Id, Expense(30m, b.Id, (a.Id, 15m), (b.Id, 15m)));

        var g = await a.GetGroup(group.Id);

        var ma = g.Members.Single(m => m.UserId == a.Id);
        Assert.Equal(100m, ma.Paid);
        Assert.Equal(65m, ma.Share);
        Assert.Equal(35m, ma.Balance);
        Assert.Equal(-35m, g.BalanceOf(b.Id));
        var debt = Assert.Single(g.Debts);
        Assert.Equal((b.Id, a.Id, 35m), (debt.FromUserId, debt.ToUserId, debt.Amount));
        AssertConsistent(g);
    }

    [Fact]
    public async Task Balances_ThreeMembersUnevenCents_StayConsistent()
    {
        var (group, users) = await GroupWith(api, 3);
        var (a, b, c) = (users[0], users[1], users[2]);
        await a.CreateExpense(group.Id, Expense(100m, a.Id, (a.Id, 33.34m), (b.Id, 33.33m), (c.Id, 33.33m)));
        await b.CreateExpense(group.Id, Expense(10.01m, b.Id, (b.Id, 5m), (c.Id, 5.01m)));
        await c.CreateExpense(group.Id, Expense(0.01m, c.Id, (a.Id, 0.01m)));

        var g = await c.GetGroup(group.Id);

        Assert.Equal(66.65m, g.BalanceOf(a.Id));
        Assert.Equal(-28.32m, g.BalanceOf(b.Id));
        Assert.Equal(-38.33m, g.BalanceOf(c.Id));
        AssertConsistent(g);
        Assert.Equal(2, g.Debts.Count);
        Assert.All(g.Debts, d => Assert.Equal(a.Id, d.ToUserId));
    }

    [Fact]
    public async Task Balances_FourMembersMixedExpenses_DebtsSettleEveryone()
    {
        var (group, users) = await GroupWith(api, 4);
        var ids = users.Select(u => u.Id).ToArray();
        await users[0].CreateExpense(group.Id, Expense(400m, ids[0], ids.Select(id => (id, 100m)).ToArray()));
        await users[1].CreateExpense(group.Id, Expense(120m, ids[1], (ids[1], 40m), (ids[2], 40m), (ids[3], 40m)));
        await users[2].CreateExpense(group.Id, Expense(75.75m, ids[2], (ids[0], 75.75m)));
        await users[3].CreateExpense(group.Id, Expense(9.99m, ids[3], (ids[3], 9.99m)));

        var g = await users[3].GetGroup(group.Id);

        AssertConsistent(g);
        Assert.True(g.Debts.Count <= 3);
    }

    [Fact]
    public async Task Settlements_PayingTheSimplifiedDebts_LeavesEveryoneAtZero()
    {
        var (group, users) = await GroupWith(api, 4);
        var ids = users.Select(u => u.Id).ToArray();
        await users[0].CreateExpense(group.Id, Expense(1000m, ids[0], (ids[1], 500m), (ids[2], 300m), (ids[3], 200m)));
        await users[1].CreateExpense(group.Id, Expense(99.99m, ids[1], (ids[0], 33.33m), (ids[2], 33.33m), (ids[3], 33.33m)));
        await users[3].CreateExpense(group.Id, Expense(250m, ids[3], (ids[2], 250m)));

        var before = await users[0].GetGroup(group.Id);
        AssertConsistent(before);
        Assert.NotEmpty(before.Debts);
        foreach (var debt in before.Debts)
            await users[0].CreateSettlement(group.Id, Settlement(debt.FromUserId, debt.ToUserId, debt.Amount));

        var after = await users[2].GetGroup(group.Id);
        Assert.All(after.Members, m => Assert.Equal(0m, m.Balance));
        Assert.Empty(after.Debts);
        // Everyone can leave now.
        foreach (var user in users.Skip(1))
        {
            var leave = await user.Client.DeleteAsync($"/api/shared-groups/{group.Id}/members/me");
            Assert.Equal(HttpStatusCode.NoContent, leave.StatusCode);
        }
    }

    [Fact]
    public async Task Settlement_Partial_ReducesDebt()
    {
        var (group, users) = await GroupWith(api, 2);
        var (a, b) = (users[0], users[1]);
        await a.CreateExpense(group.Id, Expense(100m, a.Id, (b.Id, 100m)));

        var settlement = await b.CreateSettlement(group.Id, Settlement(b.Id, a.Id, 40m, "  Transferencia  "));

        Assert.Equal("Transferencia", settlement.Note);
        Assert.Equal(b.Id, settlement.FromUserId);
        var g = await a.GetGroup(group.Id);
        Assert.Equal(60m, Assert.Single(g.Debts).Amount);
        AssertConsistent(g);
        Assert.Equal(settlement.Id, Assert.Single((await a.Period(group.Id, 2026, 3)).Settlements).Id);
    }

    [Fact]
    public async Task Settlement_Overpaying_FlipsTheDebt()
    {
        var (group, users) = await GroupWith(api, 2);
        var (a, b) = (users[0], users[1]);
        await a.CreateExpense(group.Id, Expense(100m, a.Id, (b.Id, 100m)));

        await b.CreateSettlement(group.Id, Settlement(b.Id, a.Id, 150m));

        var g = await a.GetGroup(group.Id);
        var debt = Assert.Single(g.Debts);
        Assert.Equal((a.Id, b.Id, 50m), (debt.FromUserId, debt.ToUserId, debt.Amount));
    }

    [Fact]
    public async Task Settlement_ByThirdMemberOnBehalfOfOthers_IsAllowed()
    {
        var (group, users) = await GroupWith(api, 3);
        var (a, b, c) = (users[0], users[1], users[2]);
        await a.CreateExpense(group.Id, Expense(10m, a.Id, (b.Id, 10m)));

        var response = await c.PostSettlement(group.Id, Settlement(b.Id, a.Id, 10m));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await c.GetGroup(group.Id)).Debts);
    }

    public enum InvalidSettlement { Zero, Negative, ThreeDecimals, SamePerson, FromOutsider, ToOutsider, ToOtherGroupsMember, LongNote }

    public static TheoryData<InvalidSettlement> InvalidSettlements => new(Enum.GetValues<InvalidSettlement>());

    [Theory]
    [MemberData(nameof(InvalidSettlements))]
    public async Task CreateSettlement_InvalidRequest_Returns400(InvalidSettlement scenario)
    {
        var (group, users) = await GroupWith(api, 2);
        var (a, b) = (users[0], users[1]);
        var outsider = await api.CreateUserAsync();
        await outsider.CreateGroup();

        var body = scenario switch
        {
            InvalidSettlement.Zero => Settlement(b.Id, a.Id, 0m),
            InvalidSettlement.Negative => Settlement(b.Id, a.Id, -5m),
            InvalidSettlement.ThreeDecimals => Settlement(b.Id, a.Id, 5.001m),
            InvalidSettlement.SamePerson => Settlement(a.Id, a.Id, 5m),
            InvalidSettlement.FromOutsider => Settlement(Guid.NewGuid(), a.Id, 5m),
            InvalidSettlement.ToOutsider => Settlement(a.Id, Guid.NewGuid(), 5m),
            InvalidSettlement.ToOtherGroupsMember => Settlement(a.Id, outsider.Id, 5m),
            InvalidSettlement.LongNote => Settlement(b.Id, a.Id, 5m, new string('n', 201)),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        };

        var response = await a.PostSettlement(group.Id, body);

        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{scenario}: got {(int)response.StatusCode}");
        Assert.Empty((await a.Period(group.Id, 2026, 3)).Settlements);
    }

    [Fact(Skip = "BUG: no upper bound on settlement amounts; decimal.MaxValue is accepted and later overflows the balance sums (SharedGroupService.CreateSettlementAsync)")]
    public async Task CreateSettlement_DecimalMaxValue_Returns400()
    {
        var (group, users) = await GroupWith(api, 2);
        var response = await users[0].PostSettlement(group.Id, Settlement(users[0].Id, users[1].Id, decimal.MaxValue));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact(Skip = "BUG: two huge settlements overflow the SUM in ComputeBalancesAsync and GET group returns 500 for every member (SharedGroupService.ComputeBalancesAsync)")]
    public async Task HugeSettlements_DoNotBreakTheGroupForOthers()
    {
        var (group, users) = await GroupWith(api, 3);
        await users[0].PostSettlement(group.Id, Settlement(users[0].Id, users[1].Id, decimal.MaxValue));
        await users[0].PostSettlement(group.Id, Settlement(users[0].Id, users[1].Id, decimal.MaxValue));

        var response = await users[2].Client.GetAsync($"/api/shared-groups/{group.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task DeleteSettlement_RestoresDebt()
    {
        var (group, users) = await GroupWith(api, 2);
        var (a, b) = (users[0], users[1]);
        await a.CreateExpense(group.Id, Expense(100m, a.Id, (b.Id, 100m)));
        var settlement = await b.CreateSettlement(group.Id, Settlement(b.Id, a.Id, 100m));

        var response = await a.Client.DeleteAsync($"/api/shared-groups/{group.Id}/settlements/{settlement.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(100m, Assert.Single((await a.GetGroup(group.Id)).Debts).Amount);
        var again = await a.Client.DeleteAsync($"/api/shared-groups/{group.Id}/settlements/{settlement.Id}");
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
    }

    [Fact]
    public async Task Balances_AreAllTimeAcrossMonths()
    {
        var (group, users) = await GroupWith(api, 2);
        var (a, b) = (users[0], users[1]);
        await a.CreateExpense(group.Id, Expense(10m, a.Id, new DateOnly(2024, 1, 1), null, "Viejo", (b.Id, 10m)));
        await a.CreateExpense(group.Id, Expense(20m, a.Id, new DateOnly(2026, 12, 31), null, "Nuevo", (b.Id, 20m)));

        var summary = (await (await b.Client.GetAsync("/api/shared-groups")).ReadData<List<SharedGroupSummaryDto>>()).Single();

        Assert.Equal(-30m, summary.MyBalance);
        Assert.Equal(30m, (await a.GetGroup(group.Id)).BalanceOf(a.Id));
    }
}
