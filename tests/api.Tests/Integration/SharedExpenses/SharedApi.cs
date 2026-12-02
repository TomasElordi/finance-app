using System.Net;
using api.DTOs;
using api.Tests.Integration.Infrastructure;

namespace api.Tests.Integration.SharedExpenses;

internal static class SharedApi
{
    public static readonly DateOnly Day = new(2026, 3, 10);

    public static async Task<SharedGroupDetailDto> CreateGroup(this TestUser user, string name = "Casa")
    {
        var response = await user.Client.PostJson("/api/shared-groups", new { Name = name });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadData<SharedGroupDetailDto>();
    }

    public static async Task<SharedGroupDetailDto> Join(this TestUser user, string code)
    {
        var response = await user.Client.PostJson("/api/shared-groups/join", new { Code = code });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadData<SharedGroupDetailDto>();
    }

    public static async Task<SharedGroupDetailDto> GetGroup(this TestUser user, Guid groupId)
    {
        var response = await user.Client.GetAsync($"/api/shared-groups/{groupId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadData<SharedGroupDetailDto>();
    }

    // Creates a group owned by the first user and has the rest join it.
    public static async Task<(SharedGroupDetailDto Group, TestUser[] Members)> GroupWith(ApiFactory api, int members)
    {
        var users = new TestUser[members];
        for (var i = 0; i < members; i++)
            users[i] = await api.CreateUserAsync($"Member {i + 1}");
        var group = await users[0].CreateGroup();
        for (var i = 1; i < members; i++)
            await users[i].Join(group.InviteCode);
        return (await users[0].GetGroup(group.Id), users);
    }

    public static object Expense(decimal total, Guid paidBy, params (Guid UserId, decimal Amount)[] splits) =>
        Expense(total, paidBy, Day, null, "Gasto", splits);

    public static object Expense(decimal total, Guid paidBy, DateOnly date, Guid? categoryId, string description,
        params (Guid UserId, decimal Amount)[] splits) => new
    {
        Date = date,
        Description = description,
        Total = total,
        CategoryId = categoryId,
        PaidByUserId = paidBy,
        Splits = splits.Select(s => new { s.UserId, s.Amount }).ToList(),
    };

    public static Task<HttpResponseMessage> PostExpense(this TestUser user, Guid groupId, object body) =>
        user.Client.PostJson($"/api/shared-groups/{groupId}/expenses", body);

    public static async Task<SharedExpenseDto> CreateExpense(this TestUser user, Guid groupId, object body)
    {
        var response = await user.PostExpense(groupId, body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadData<SharedExpenseDto>();
    }

    public static object Settlement(Guid from, Guid to, decimal amount, string? note = null) => new
    {
        Date = Day,
        FromUserId = from,
        ToUserId = to,
        Amount = amount,
        Note = note,
    };

    public static Task<HttpResponseMessage> PostSettlement(this TestUser user, Guid groupId, object body) =>
        user.Client.PostJson($"/api/shared-groups/{groupId}/settlements", body);

    public static async Task<SharedSettlementDto> CreateSettlement(this TestUser user, Guid groupId, object body)
    {
        var response = await user.PostSettlement(groupId, body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadData<SharedSettlementDto>();
    }

    public static async Task<SharedPeriodDto> Period(this TestUser user, Guid groupId, int year, int month)
    {
        var response = await user.Client.GetAsync($"/api/shared-groups/{groupId}/period?year={year}&month={month}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadData<SharedPeriodDto>();
    }

    public static decimal BalanceOf(this SharedGroupDetailDto group, Guid userId) =>
        group.Members.Single(m => m.UserId == userId).Balance;

    // The invariants every group must keep: balances add up to zero, and paying the
    // simplified debts leaves every member at zero.
    public static void AssertConsistent(SharedGroupDetailDto group)
    {
        // (Paid and Share alone don't have to match: a former member keeps their share of old expenses.)
        Assert.Equal(0m, group.Members.Sum(m => m.Balance));

        var remaining = group.Members.ToDictionary(m => m.UserId, m => m.Balance);
        foreach (var debt in group.Debts)
        {
            Assert.True(debt.Amount > 0m, "Debts must be positive.");
            Assert.NotEqual(debt.FromUserId, debt.ToUserId);
            remaining[debt.FromUserId] += debt.Amount;
            remaining[debt.ToUserId] -= debt.Amount;
        }
        Assert.All(remaining.Values, b => Assert.Equal(0m, b));
        var nonZero = group.Members.Count(m => m.Balance != 0m);
        Assert.True(group.Debts.Count <= Math.Max(0, nonZero - 1),
            $"Expected at most {Math.Max(0, nonZero - 1)} payments, got {group.Debts.Count}.");
    }
}
