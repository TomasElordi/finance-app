using System.Net;
using api.DTOs;
using api.Tests.Integration.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using static api.Tests.Integration.SharedExpenses.SharedApi;

namespace api.Tests.Integration.SharedExpenses;

// Group ownership, removing members and invite codes that expire.
[Collection(ApiCollection.Name)]
public class SharedGroupMembershipTests(ApiFactory api)
{
    private static Task<HttpResponseMessage> Remove(TestUser caller, Guid groupId, Guid memberUserId) =>
        caller.Client.DeleteAsync($"/api/shared-groups/{groupId}/members/{memberUserId}");

    private static Task<HttpResponseMessage> PostJoin(TestUser user, string code) =>
        user.Client.PostJson("/api/shared-groups/join", new { Code = code });

    // ---------- Ownership ----------

    [Fact]
    public async Task CreateGroup_CreatorIsOwnerWithCodeValidFor7Days()
    {
        var user = await api.CreateUserAsync();
        var before = DateTime.UtcNow;

        var group = await user.CreateGroup();

        Assert.Equal(user.Id, group.OwnerUserId);
        Assert.True(group.IsOwner);
        Assert.InRange(group.InviteCodeExpiresAt, before.AddDays(7).AddSeconds(-5), DateTime.UtcNow.AddDays(7).AddSeconds(5));
        await using var db = api.CreateDbContext();
        Assert.Equal(user.Id, (await db.SharedGroups.SingleAsync(g => g.Id == group.Id)).OwnerUserId);
    }

    [Fact]
    public async Task GetGroup_OtherMember_SeesOwnerButIsNotOwner()
    {
        var (group, users) = await GroupWith(api, 2);

        var seen = await users[1].GetGroup(group.Id);

        Assert.Equal(users[0].Id, seen.OwnerUserId);
        Assert.False(seen.IsOwner);
    }

    [Fact]
    public async Task LeaveGroup_Owner_PassesOwnershipToOldestRemainingMember()
    {
        var (group, users) = await GroupWith(api, 3);

        var response = await users[0].Client.DeleteAsync($"/api/shared-groups/{group.Id}/members/me");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var after = await users[1].GetGroup(group.Id);
        Assert.Equal(users[1].Id, after.OwnerUserId);
        Assert.True(after.IsOwner);
        // The new owner can remove members.
        Assert.Equal(HttpStatusCode.OK, (await Remove(users[1], group.Id, users[2].Id)).StatusCode);
    }

    [Fact]
    public async Task LeaveGroup_NonOwner_KeepsOwner()
    {
        var (group, users) = await GroupWith(api, 3);

        await users[1].Client.DeleteAsync($"/api/shared-groups/{group.Id}/members/me");

        Assert.Equal(users[0].Id, (await users[0].GetGroup(group.Id)).OwnerUserId);
    }

    // ---------- Remove member ----------

    [Fact]
    public async Task RemoveMember_OwnerRemovesSettledMember_RemovesAndRotatesCode()
    {
        var (group, users) = await GroupWith(api, 3);

        var response = await Remove(users[0], group.Id, users[1].Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await response.ReadData<SharedGroupDetailDto>();
        Assert.DoesNotContain(detail.Members, m => m.UserId == users[1].Id);
        Assert.Equal(2, detail.Members.Count);
        Assert.NotEqual(group.InviteCode, detail.InviteCode);
        await using var db = api.CreateDbContext();
        Assert.False(await db.SharedGroupMembers.AnyAsync(m => m.GroupId == group.Id && m.UserId == users[1].Id));
        Assert.Equal(detail.InviteCode, (await db.SharedGroups.SingleAsync(g => g.Id == group.Id)).InviteCode);
    }

    [Fact]
    public async Task RemoveMember_RemovedMember_LosesAccessAndCantRejoinWithOldCode()
    {
        var (group, users) = await GroupWith(api, 2);

        await Remove(users[0], group.Id, users[1].Id);

        Assert.Equal(HttpStatusCode.NotFound, (await users[1].Client.GetAsync($"/api/shared-groups/{group.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostJoin(users[1], group.InviteCode)).StatusCode);
        var groups = await (await users[1].Client.GetAsync("/api/shared-groups")).ReadData<List<SharedGroupSummaryDto>>();
        Assert.DoesNotContain(groups, g => g.Id == group.Id);
    }

    [Fact]
    public async Task RemoveMember_RemovedMemberCanRejoinWithNewCode()
    {
        var (group, users) = await GroupWith(api, 2);
        var detail = await (await Remove(users[0], group.Id, users[1].Id)).ReadData<SharedGroupDetailDto>();

        var rejoined = await users[1].Join(detail.InviteCode);

        Assert.Contains(rejoined.Members, m => m.UserId == users[1].Id);
    }

    [Fact]
    public async Task RemoveMember_NotOwner_Returns403AndKeepsMember()
    {
        var (group, users) = await GroupWith(api, 3);

        var response = await Remove(users[1], group.Id, users[2].Id);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(3, (await users[0].GetGroup(group.Id)).Members.Count);
    }

    [Fact]
    public async Task RemoveMember_NotOwnerTryingToRemoveOwner_Returns403()
    {
        var (group, users) = await GroupWith(api, 2);

        var response = await Remove(users[1], group.Id, users[0].Id);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(2, (await users[0].GetGroup(group.Id)).Members.Count);
    }

    [Fact]
    public async Task RemoveMember_OwnerRemovingThemselves_Returns400()
    {
        var (group, users) = await GroupWith(api, 2);

        var response = await Remove(users[0], group.Id, users[0].Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(2, (await users[0].GetGroup(group.Id)).Members.Count);
    }

    [Fact]
    public async Task RemoveMember_MemberWithDebt_Returns400AndKeepsMember()
    {
        var (group, users) = await GroupWith(api, 2);
        await users[0].CreateExpense(group.Id, Expense(100m, users[0].Id, (users[0].Id, 50m), (users[1].Id, 50m)));

        var response = await Remove(users[0], group.Id, users[1].Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var after = await users[0].GetGroup(group.Id);
        Assert.Equal(2, after.Members.Count);
        Assert.Equal(group.InviteCode, after.InviteCode);
    }

    [Fact]
    public async Task RemoveMember_MemberOwedMoney_Returns400()
    {
        var (group, users) = await GroupWith(api, 2);
        await users[1].CreateExpense(group.Id, Expense(100m, users[1].Id, (users[0].Id, 50m), (users[1].Id, 50m)));

        var response = await Remove(users[0], group.Id, users[1].Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task RemoveMember_AfterSettling_IsAllowedAndKeepsGroupBalanced()
    {
        var (group, users) = await GroupWith(api, 3);
        await users[0].CreateExpense(group.Id, Expense(90m, users[0].Id, (users[0].Id, 30m), (users[1].Id, 30m), (users[2].Id, 30m)));
        await users[0].CreateSettlement(group.Id, Settlement(users[1].Id, users[0].Id, 30m));

        var response = await Remove(users[0], group.Id, users[1].Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var after = await users[0].GetGroup(group.Id);
        AssertConsistent(after);
        Assert.Equal(-30m, after.BalanceOf(users[2].Id));
    }

    [Fact]
    public async Task RemoveMember_UserNotInGroup_Returns404()
    {
        var (group, users) = await GroupWith(api, 2);
        var outsider = await api.CreateUserAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await Remove(users[0], group.Id, outsider.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Remove(users[0], group.Id, Guid.NewGuid())).StatusCode);
    }

    [Fact]
    public async Task RemoveMember_MemberOfAnotherGroup_Returns404AndDoesNotTouchThatGroup()
    {
        var (group, users) = await GroupWith(api, 2);
        var (otherGroup, otherUsers) = await GroupWith(api, 2);

        var response = await Remove(users[0], group.Id, otherUsers[1].Id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(2, (await otherUsers[0].GetGroup(otherGroup.Id)).Members.Count);
    }

    [Fact]
    public async Task RemoveMember_CallerNotInGroup_Returns404AndKeepsMember()
    {
        // Even the owner of another group can't tell this group exists.
        var (group, users) = await GroupWith(api, 2);
        var (_, intruders) = await GroupWith(api, 1);

        var response = await Remove(intruders[0], group.Id, users[1].Id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(2, (await users[0].GetGroup(group.Id)).Members.Count);
    }

    [Fact]
    public async Task RemoveMember_UnknownGroup_Returns404()
    {
        var user = await api.CreateUserAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await Remove(user, Guid.NewGuid(), Guid.NewGuid())).StatusCode);
    }

    [Fact]
    public async Task RemoveMember_WithoutToken_Returns401()
    {
        var (group, users) = await GroupWith(api, 2);

        var response = await api.CreateClient().DeleteAsync($"/api/shared-groups/{group.Id}/members/{users[1].Id}");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task LeaveGroup_MeRoute_StillLeaves()
    {
        // The {memberUserId:guid} route must not swallow members/me.
        var (group, users) = await GroupWith(api, 2);

        var response = await users[1].Client.DeleteAsync($"/api/shared-groups/{group.Id}/members/me");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    // ---------- Invite code expiry ----------

    [Fact]
    public async Task JoinGroup_ExpiredCode_Returns404AndDoesNotJoin()
    {
        var owner = await api.CreateUserAsync();
        var joiner = await api.CreateUserAsync();
        var group = await owner.CreateGroup();
        await using (var db = api.CreateDbContext())
            await db.SharedGroups.Where(g => g.Id == group.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(g => g.InviteCodeExpiresAt, DateTime.UtcNow.AddMinutes(-1)));

        var response = await PostJoin(joiner, group.InviteCode);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Single((await owner.GetGroup(group.Id)).Members);
    }

    [Fact]
    public async Task JoinGroup_CodeAboutToExpire_StillWorks()
    {
        var owner = await api.CreateUserAsync();
        var joiner = await api.CreateUserAsync();
        var group = await owner.CreateGroup();
        await using (var db = api.CreateDbContext())
            await db.SharedGroups.Where(g => g.Id == group.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(g => g.InviteCodeExpiresAt, DateTime.UtcNow.AddMinutes(1)));

        var joined = await joiner.Join(group.InviteCode);

        Assert.Equal(2, joined.Members.Count);
    }

    [Fact]
    public async Task RegenerateInviteCode_ExpiredCode_GivesNewCodeValidFor7Days()
    {
        var (group, users) = await GroupWith(api, 2);
        await using (var db = api.CreateDbContext())
            await db.SharedGroups.Where(g => g.Id == group.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(g => g.InviteCodeExpiresAt, DateTime.UtcNow.AddDays(-3)));

        // Any member can regenerate, not just the owner.
        var response = await users[1].Client.PostAsync($"/api/shared-groups/{group.Id}/invite-code", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await response.ReadData<SharedGroupDetailDto>();
        Assert.NotEqual(group.InviteCode, detail.InviteCode);
        Assert.InRange(detail.InviteCodeExpiresAt, DateTime.UtcNow.AddDays(7).AddMinutes(-1), DateTime.UtcNow.AddDays(7).AddMinutes(1));
        var joiner = await api.CreateUserAsync();
        Assert.Equal(3, (await joiner.Join(detail.InviteCode)).Members.Count);
        Assert.Equal(HttpStatusCode.NotFound, (await PostJoin(await api.CreateUserAsync(), group.InviteCode)).StatusCode);
    }

    [Fact]
    public async Task RegenerateInviteCode_NotMember_Returns404AndKeepsCode()
    {
        var (group, users) = await GroupWith(api, 1);
        var outsider = await api.CreateUserAsync();

        var response = await outsider.Client.PostAsync($"/api/shared-groups/{group.Id}/invite-code", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(group.InviteCode, (await users[0].GetGroup(group.Id)).InviteCode);
    }

    [Fact]
    public async Task JoinGroup_RateLimited_Returns429AfterTooManyAttempts()
    {
        using var limited = api.WithWebHostBuilder(b => b.UseSetting("RateLimiting:Enabled", "true"));
        var client = limited.CreateClient();
        var user = await api.CreateUserAsync();
        client.DefaultRequestHeaders.Authorization = user.Client.DefaultRequestHeaders.Authorization;

        HttpStatusCode last = HttpStatusCode.OK;
        for (var i = 0; i < 31; i++)
            last = (await client.PostJson("/api/shared-groups/join", new { Code = "ZZZZZZZZ" })).StatusCode;

        Assert.Equal(HttpStatusCode.TooManyRequests, last);
    }
}
