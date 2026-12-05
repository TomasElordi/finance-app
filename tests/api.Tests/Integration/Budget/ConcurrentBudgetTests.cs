using System.Net;
using api.DTOs;
using api.Mcp;
using api.Tests.Integration.Accounting;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static api.Tests.Integration.Budget.BudgetTests;

namespace api.Tests.Integration.Budget;

// Budget upserts that run at the same time. The upsert used to save item by item: two
// requests inserting the same rows hit the unique index (500) and left part of the
// request saved. Now each request is all or nothing and they run one after the other.
[Collection(ApiCollection.Name)]
public class ConcurrentBudgetTests(ApiFactory api)
{
    private const int Rounds = 5;

    // Request k sets every account to k, so a mix of amounts means requests interleaved.
    [Theory]
    [InlineData(2)]
    [InlineData(8)]
    public async Task Upsert_SameRowsInParallel_AllSucceedAndOneRequestWinsWhole(int concurrency)
    {
        for (var round = 0; round < Rounds; round++)
        {
            var user = await api.CreateUserAsync();
            var chart = await user.CreateChartAsync();
            Guid[] accounts = [chart.Groceries.GroupId, chart.Transport.GroupId];

            var responses = await Task.WhenAll(Enumerable.Range(1, concurrency).Select(k =>
                UpsertAsync(user, accounts.Select(a => Item(a, 2026, 3, k)).ToArray())));

            Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
            await using var db = api.CreateDbContext();
            var rows = await db.Budgets.Where(b => b.UserId == user.Id).ToListAsync();
            Assert.Equal(accounts.Order(), rows.Select(b => b.GroupId).Order());
            Assert.Single(rows.Select(b => b.Amount).Distinct());
        }
    }

    [Fact]
    public async Task Upsert_SameRowsInParallelFromRestAndMcp_AllSucceed()
    {
        for (var round = 0; round < Rounds; round++)
        {
            var user = await api.CreateUserAsync();
            var chart = await user.CreateChartAsync();

            async Task<object> ViaMcp(decimal amount)
            {
                using var mcp = new McpSession(api, user.Id);
                return await mcp.Budgets.SetBudgets(2026, 3,
                    [new BudgetInput { GroupId = chart.Groceries.GroupId, Amount = amount }, new BudgetInput { GroupId = chart.Transport.GroupId, Amount = amount }]);
            }

            var rest = Task.WhenAll(Enumerable.Range(1, 3).Select(k =>
                UpsertAsync(user, Item(chart.Groceries.GroupId, 2026, 3, k), Item(chart.Transport.GroupId, 2026, 3, k))));
            var mcp = Task.WhenAll(Enumerable.Range(4, 3).Select(k => ViaMcp(k)));
            await Task.WhenAll(rest, mcp);

            Assert.All(rest.Result, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
            Assert.All(mcp.Result, r => Assert.IsType<List<BudgetResponseDto>>(r));
            await using var db = api.CreateDbContext();
            var rows = await db.Budgets.Where(b => b.UserId == user.Id).ToListAsync();
            Assert.Equal(2, rows.Count);
            Assert.Single(rows.Select(b => b.Amount).Distinct());
        }
    }

    [Fact]
    public async Task ReplicatePrevious_InParallel_CopiesOnlyOnce()
    {
        for (var round = 0; round < Rounds; round++)
        {
            var user = await api.CreateUserAsync();
            var chart = await user.CreateChartAsync();
            Assert.Equal(HttpStatusCode.OK, (await UpsertAsync(user, Item(chart.Groceries.GroupId, 2026, 3, 500), Item(chart.Transport.GroupId, 2026, 3, 100))).StatusCode);

            var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
                user.Client.PostAsync("/api/budget/replicate-previous?year=2026&month=4", null)));

            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
            Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.OK),
                r => Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode));
            await using var db = api.CreateDbContext();
            Assert.Equal(2, await db.Budgets.CountAsync(b => b.UserId == user.Id && b.Year == 2026 && b.Month == 4));
        }
    }

    [Fact]
    public async Task Upsert_DifferentUsersInParallel_EachGetsTheirOwnRows()
    {
        var users = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => api.CreateUserAsync()));
        var charts = await Task.WhenAll(users.Select(u => u.CreateChartAsync()));

        var responses = await Task.WhenAll(users.Select((u, i) => UpsertAsync(u, Item(charts[i].Groceries.GroupId, 2026, 3, 100 + i))));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        await using var db = api.CreateDbContext();
        for (var i = 0; i < users.Length; i++)
            Assert.Equal(100 + i, (await db.Budgets.SingleAsync(b => b.UserId == users[i].Id)).Amount);
    }
}
