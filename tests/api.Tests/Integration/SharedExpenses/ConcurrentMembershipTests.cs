using System.Net;
using api.Models;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static api.Tests.Integration.SharedExpenses.SharedApi;

namespace api.Tests.Integration.SharedExpenses;

// Membership changes that run at the same time: joins near the member limit, the last
// members leaving, removals, and expenses that touch someone who is leaving. Each round
// repeats the race to widen the window, as one round alone only caught it now and then.
[Collection(ApiCollection.Name)]
public class ConcurrentMembershipTests(ApiFactory api)
{
    private const int MaxMembers = 20;
    private const int Rounds = 5;

    private static Task<HttpResponseMessage> Leave(TestUser user, Guid groupId) =>
        user.Client.DeleteAsync($"/api/shared-groups/{groupId}/members/me");

    private static Task<HttpResponseMessage> Remove(TestUser caller, Guid groupId, Guid memberUserId) =>
        caller.Client.DeleteAsync($"/api/shared-groups/{groupId}/members/{memberUserId}");

    // Fills the group straight in the database: joining one by one over HTTP is slow.
    private async Task FillGroupAsync(Guid groupId, int members)
    {
        var users = await Task.WhenAll(Enumerable.Range(0, members).Select(_ => api.CreateUserAsync()));
        await using var db = api.CreateDbContext();
        foreach (var user in users)
            db.SharedGroupMembers.Add(new SharedGroupMember { Id = Guid.NewGuid(), GroupId = groupId, UserId = user.Id, JoinedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Join_InParallelNearTheLimit_NeverExceedsMaxMembers()
    {
        for (var round = 0; round < 3; round++)
        {
            var owner = await api.CreateUserAsync();
            var group = await owner.CreateGroup();
            await FillGroupAsync(group.Id, MaxMembers - 3);
            var joiners = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => api.CreateUserAsync()));

            var responses = await Task.WhenAll(joiners.Select(u =>
                u.Client.PostJson("/api/shared-groups/join", new { Code = group.InviteCode })));

            Assert.Equal(2, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
            Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.OK),
                r => Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode));
            await using var db = api.CreateDbContext();
            Assert.Equal(MaxMembers, await db.SharedGroupMembers.CountAsync(m => m.GroupId == group.Id));
        }
    }

    [Fact]
    public async Task Leave_LastTwoMembersInParallel_DeletesTheGroup()
    {
        for (var round = 0; round < Rounds; round++)
        {
            var (group, users) = await GroupWith(api, 2);

            var responses = await Task.WhenAll(users.Select(u => Leave(u, group.Id)));

            Assert.All(responses, r => Assert.Equal(HttpStatusCode.NoContent, r.StatusCode));
            await using var db = api.CreateDbContext();
            Assert.False(await db.SharedGroups.AnyAsync(g => g.Id == group.Id));
            Assert.False(await db.SharedGroupMembers.AnyAsync(m => m.GroupId == group.Id));
        }
    }

    // The owner hands the group to the oldest remaining member, who is leaving too.
    [Fact]
    public async Task Leave_OwnerAndNextOwnerInParallel_GroupKeepsAMemberAsOwner()
    {
        for (var round = 0; round < Rounds; round++)
        {
            var (group, users) = await GroupWith(api, 3);

            var responses = await Task.WhenAll(Leave(users[0], group.Id), Leave(users[1], group.Id));

            Assert.All(responses, r => Assert.Equal(HttpStatusCode.NoContent, r.StatusCode));
            await using var db = api.CreateDbContext();
            var stored = await db.SharedGroups.SingleAsync(g => g.Id == group.Id);
            Assert.Equal(users[2].Id, stored.OwnerUserId);
            Assert.Equal([users[2].Id], await db.SharedGroupMembers.Where(m => m.GroupId == group.Id).Select(m => m.UserId).ToListAsync());
        }
    }

    [Fact]
    public async Task RemoveAndLeave_SameMemberInParallel_OneWinsWithoutErrors()
    {
        for (var round = 0; round < Rounds; round++)
        {
            var (group, users) = await GroupWith(api, 3);

            var removed = Remove(users[0], group.Id, users[1].Id);
            var left = Leave(users[1], group.Id);
            await Task.WhenAll(removed, left);

            // Whoever comes second finds the membership gone.
            Assert.Contains(removed.Result.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.NotFound });
            Assert.Contains(left.Result.StatusCode, new[] { HttpStatusCode.NoContent, HttpStatusCode.NotFound });
            Assert.Equal(1, new[] { removed.Result.StatusCode == HttpStatusCode.OK, left.Result.StatusCode == HttpStatusCode.NoContent }.Count(x => x));
            await using var db = api.CreateDbContext();
            Assert.Equal(2, await db.SharedGroupMembers.CountAsync(m => m.GroupId == group.Id));
            Assert.False(await db.SharedGroupMembers.AnyAsync(m => m.GroupId == group.Id && m.UserId == users[1].Id));
        }
    }

    // A member with a zero balance leaves while someone adds an expense they share. Either
    // the expense comes first (and they can't leave owing money) or they leave first (and
    // the expense can't include them), never both.
    [Fact]
    public async Task LeaveAndExpense_InParallel_NeverLeavesAFormerMemberOwingMoney()
    {
        for (var round = 0; round < 10; round++)
        {
            var (group, users) = await GroupWith(api, 3);
            var leaver = users[2];

            var expense = users[0].PostExpense(group.Id, Expense(90m, users[0].Id, (users[0].Id, 45m), (leaver.Id, 45m)));
            var left = Leave(leaver, group.Id);
            await Task.WhenAll(expense, left);

            var expenseOk = expense.Result.StatusCode == HttpStatusCode.OK;
            var leftOk = left.Result.StatusCode == HttpStatusCode.NoContent;
            Assert.True(expenseOk ^ leftOk, $"expense: {expense.Result.StatusCode}, leave: {left.Result.StatusCode}");
            Assert.Equal(HttpStatusCode.BadRequest, expenseOk ? left.Result.StatusCode : expense.Result.StatusCode);
            AssertConsistent(await users[0].GetGroup(group.Id));
        }
    }

    // Same race with a payment from the member who is leaving.
    [Fact]
    public async Task LeaveAndSettlement_InParallel_NeverLeavesAFormerMemberWithABalance()
    {
        for (var round = 0; round < 10; round++)
        {
            var (group, users) = await GroupWith(api, 3);
            var leaver = users[2];

            var payment = users[0].PostSettlement(group.Id, Settlement(leaver.Id, users[0].Id, 30m));
            var left = Leave(leaver, group.Id);
            await Task.WhenAll(payment, left);

            var paymentOk = payment.Result.StatusCode == HttpStatusCode.OK;
            var leftOk = left.Result.StatusCode == HttpStatusCode.NoContent;
            Assert.True(paymentOk ^ leftOk, $"payment: {payment.Result.StatusCode}, leave: {left.Result.StatusCode}");
            AssertConsistent(await users[0].GetGroup(group.Id));
        }
    }
}
