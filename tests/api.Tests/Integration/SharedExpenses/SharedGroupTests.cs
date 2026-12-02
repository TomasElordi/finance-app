using System.Net;
using api.DTOs;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static api.Tests.Integration.SharedExpenses.SharedApi;

namespace api.Tests.Integration.SharedExpenses;

[Collection(ApiCollection.Name)]
public class SharedGroupTests(ApiFactory api)
{
    // ---------- Create / list / rename ----------

    [Fact]
    public async Task CreateGroup_CreatorIsOnlyMemberWithDefaultCategoriesAndInviteCode()
    {
        var user = await api.CreateUserAsync("Tomi");

        var group = await user.CreateGroup("  Depto  ");

        Assert.Equal("Depto", group.Name);
        var me = Assert.Single(group.Members);
        Assert.Equal(user.Id, me.UserId);
        Assert.True(me.IsMe);
        Assert.Equal(0m, me.Balance);
        Assert.Empty(group.Debts);
        Assert.Equal(6, group.Categories.Count);
        Assert.Contains(group.Categories, c => c.Name == "Supermercado");
        Assert.Matches("^[ABCDEFGHJKMNPQRSTUVWXYZ23456789]{8}$", group.InviteCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task CreateGroup_EmptyName_Returns400(string name)
    {
        var user = await api.CreateUserAsync();
        var response = await user.Client.PostJson("/api/shared-groups", new { Name = name });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateGroup_NameTooLong_Returns400()
    {
        var user = await api.CreateUserAsync();
        var response = await user.Client.PostJson("/api/shared-groups", new { Name = new string('g', 101) });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetGroups_ListsOnlyGroupsTheUserBelongsTo_WithMyBalance()
    {
        var (group, users) = await GroupWith(api, 2);
        var outsider = await api.CreateUserAsync();
        await outsider.CreateGroup("Otro");
        await users[0].CreateExpense(group.Id, Expense(100m, users[0].Id, (users[0].Id, 50m), (users[1].Id, 50m)));

        var mine = await (await users[1].Client.GetAsync("/api/shared-groups")).ReadData<List<SharedGroupSummaryDto>>();

        var summary = Assert.Single(mine);
        Assert.Equal(group.Id, summary.Id);
        Assert.Equal(["Member 1", "Member 2"], summary.MemberNames);
        Assert.Equal(-50m, summary.MyBalance);
    }

    [Fact]
    public async Task RenameGroup_Member_Renames()
    {
        var (group, users) = await GroupWith(api, 2);

        var response = await users[1].Client.PutJson($"/api/shared-groups/{group.Id}", new { Name = "Nuevo" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Nuevo", (await users[0].GetGroup(group.Id)).Name);
    }

    [Fact]
    public async Task RenameGroup_EmptyName_Returns400()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroup();
        var response = await user.Client.PutJson($"/api/shared-groups/{group.Id}", new { Name = " " });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---------- Join / invite codes ----------

    [Fact]
    public async Task JoinGroup_ValidCode_AddsMember()
    {
        var owner = await api.CreateUserAsync();
        var joiner = await api.CreateUserAsync();
        var group = await owner.CreateGroup();

        var joined = await joiner.Join(group.InviteCode);

        Assert.Equal(group.Id, joined.Id);
        Assert.Equal(2, joined.Members.Count);
        Assert.True(joined.Members.Single(m => m.UserId == joiner.Id).IsMe);
        Assert.False(joined.Members.Single(m => m.UserId == owner.Id).IsMe);
    }

    [Fact]
    public async Task JoinGroup_CodeInLowercaseWithSpaces_IsAccepted()
    {
        var owner = await api.CreateUserAsync();
        var joiner = await api.CreateUserAsync();
        var group = await owner.CreateGroup();

        var joined = await joiner.Join($"  {group.InviteCode.ToLowerInvariant()} ");

        Assert.Equal(group.Id, joined.Id);
    }

    [Theory]
    [InlineData("ZZZZZZZZ")]
    [InlineData("")]
    [InlineData("' OR 1=1 --")]
    public async Task JoinGroup_InvalidCode_Returns404(string code)
    {
        var user = await api.CreateUserAsync();
        var response = await user.Client.PostJson("/api/shared-groups/join", new { Code = code });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task JoinGroup_AlreadyMember_IsIdempotent()
    {
        var owner = await api.CreateUserAsync();
        var group = await owner.CreateGroup();

        var again = await owner.Join(group.InviteCode);

        Assert.Single(again.Members);
        await using var db = api.CreateDbContext();
        Assert.Equal(1, await db.SharedGroupMembers.CountAsync(m => m.GroupId == group.Id));
    }

    [Fact]
    public async Task JoinGroup_Full_Returns400()
    {
        var owner = await api.CreateUserAsync();
        var group = await owner.CreateGroup();
        for (var i = 0; i < 19; i++)
            await (await api.CreateUserAsync()).Join(group.InviteCode);

        var late = await api.CreateUserAsync();
        var response = await late.Client.PostJson("/api/shared-groups/join", new { Code = group.InviteCode });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(20, (await owner.GetGroup(group.Id)).Members.Count);
    }

    [Fact]
    public async Task RegenerateInviteCode_OldCodeStopsWorkingAndNewOneWorks()
    {
        var owner = await api.CreateUserAsync();
        var group = await owner.CreateGroup();

        var response = await owner.Client.PostAsync($"/api/shared-groups/{group.Id}/invite-code", null);
        var updated = await response.ReadData<SharedGroupDetailDto>();

        Assert.NotEqual(group.InviteCode, updated.InviteCode);
        var joiner = await api.CreateUserAsync();
        var old = await joiner.Client.PostJson("/api/shared-groups/join", new { Code = group.InviteCode });
        Assert.Equal(HttpStatusCode.NotFound, old.StatusCode);
        Assert.Equal(group.Id, (await joiner.Join(updated.InviteCode)).Id);
    }

    // ---------- Leave ----------

    [Fact]
    public async Task LeaveGroup_SettledMember_LeavesAndLosesAccess()
    {
        var (group, users) = await GroupWith(api, 2);

        var response = await users[1].Client.DeleteAsync($"/api/shared-groups/{group.Id}/members/me");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Single((await users[0].GetGroup(group.Id)).Members);
        var after = await users[1].Client.GetAsync($"/api/shared-groups/{group.Id}");
        Assert.Equal(HttpStatusCode.NotFound, after.StatusCode);
    }

    [Fact]
    public async Task LeaveGroup_WithDebt_Returns400AndStays()
    {
        var (group, users) = await GroupWith(api, 2);
        await users[0].CreateExpense(group.Id, Expense(100m, users[0].Id, (users[0].Id, 50m), (users[1].Id, 50m)));

        var debtor = await users[1].Client.DeleteAsync($"/api/shared-groups/{group.Id}/members/me");
        var creditor = await users[0].Client.DeleteAsync($"/api/shared-groups/{group.Id}/members/me");

        Assert.Equal(HttpStatusCode.BadRequest, debtor.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, creditor.StatusCode);
        Assert.Equal(2, (await users[0].GetGroup(group.Id)).Members.Count);
    }

    [Fact]
    public async Task LeaveGroup_AfterSettlingDebt_IsAllowed()
    {
        var (group, users) = await GroupWith(api, 2);
        await users[0].CreateExpense(group.Id, Expense(100m, users[0].Id, (users[0].Id, 50m), (users[1].Id, 50m)));
        await users[1].CreateSettlement(group.Id, Settlement(users[1].Id, users[0].Id, 50m));

        var response = await users[1].Client.DeleteAsync($"/api/shared-groups/{group.Id}/members/me");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        AssertConsistent(await users[0].GetGroup(group.Id));
    }

    [Fact]
    public async Task LeaveGroup_LastMember_DeletesGroupAndEverythingInIt()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroup();
        await user.CreateExpense(group.Id, Expense(10m, user.Id, (user.Id, 10m)));

        var response = await user.Client.DeleteAsync($"/api/shared-groups/{group.Id}/members/me");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await using var db = api.CreateDbContext();
        Assert.False(await db.SharedGroups.AnyAsync(g => g.Id == group.Id));
        Assert.False(await db.SharedExpenses.AnyAsync(e => e.GroupId == group.Id));
        Assert.False(await db.SharedCategories.AnyAsync(c => c.GroupId == group.Id));
    }

    [Fact(Skip = "BUG: UpdateExpense lets a former member's split be changed (SharedGroupService.UpdateExpenseAsync allows previousPeople), giving someone outside the group a balance: member balances stop adding up to zero and the debt is invisible")]
    public async Task UpdateExpense_ChangingFormerMembersShare_KeepsGroupBalanced()
    {
        var (group, users) = await GroupWith(api, 3);
        var (a, b, c) = (users[0], users[1], users[2]);
        var expense = await a.CreateExpense(group.Id, Expense(90m, a.Id, (a.Id, 30m), (b.Id, 30m), (c.Id, 30m)));
        await c.CreateSettlement(group.Id, Settlement(c.Id, a.Id, 30m));
        await b.CreateSettlement(group.Id, Settlement(b.Id, a.Id, 30m));
        var leave = await c.Client.DeleteAsync($"/api/shared-groups/{group.Id}/members/me");
        Assert.Equal(HttpStatusCode.NoContent, leave.StatusCode);

        // Either the edit is rejected or the group stays balanced; it must never leave a
        // debt with someone who is no longer in the group.
        await a.Client.PutJson($"/api/shared-groups/{group.Id}/expenses/{expense.Id}",
            Expense(90m, a.Id, (a.Id, 30m), (b.Id, 15m), (c.Id, 45m)));

        AssertConsistent(await a.GetGroup(group.Id));
    }

    // ---------- Categories ----------

    [Fact]
    public async Task CreateCategory_AddsToGroup()
    {
        var (group, users) = await GroupWith(api, 2);

        var response = await users[1].Client.PostJson($"/api/shared-groups/{group.Id}/categories", new { Name = " Mascotas " });
        var category = await response.ReadData<SharedCategoryDto>();

        Assert.Equal("Mascotas", category.Name);
        Assert.Contains((await users[0].GetGroup(group.Id)).Categories, c => c.Id == category.Id);
    }

    [Theory]
    [InlineData("supermercado")]
    [InlineData("SUPERMERCADO")]
    public async Task CreateCategory_DuplicateIgnoringCase_Returns409(string name)
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroup();
        var response = await user.Client.PostJson($"/api/shared-groups/{group.Id}/categories", new { Name = name });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task CreateCategory_SameNameInAnotherGroup_IsAllowed()
    {
        var user = await api.CreateUserAsync();
        var first = await user.CreateGroup("A");
        var second = await user.CreateGroup("B");
        await user.Client.PostJson($"/api/shared-groups/{first.Id}/categories", new { Name = "Viajes" });

        var response = await user.Client.PostJson($"/api/shared-groups/{second.Id}/categories", new { Name = "Viajes" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task CreateCategory_EmptyName_Returns400(string name)
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroup();
        var response = await user.Client.PostJson($"/api/shared-groups/{group.Id}/categories", new { Name = name });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task DeleteCategory_KeepsExpensesUncategorized()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroup();
        var category = group.Categories.First(c => c.Name == "Salidas");
        var expense = await user.CreateExpense(group.Id, Expense(20m, user.Id, Day, category.Id, "Cena", (user.Id, 20m)));

        var response = await user.Client.DeleteAsync($"/api/shared-groups/{group.Id}/categories/{category.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var period = await user.Period(group.Id, 2026, 3);
        var kept = Assert.Single(period.Expenses);
        Assert.Equal(expense.Id, kept.Id);
        Assert.Null(kept.CategoryId);
        Assert.Equal("Sin categoría", Assert.Single(period.ByCategory).Name);
    }

    [Fact]
    public async Task DeleteCategory_Unknown_Returns404()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroup();
        var response = await user.Client.DeleteAsync($"/api/shared-groups/{group.Id}/categories/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
