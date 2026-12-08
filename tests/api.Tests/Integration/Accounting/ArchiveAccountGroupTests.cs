using System.Net;
using System.Net.Http.Json;
using api.DTOs;
using api.Mcp;
using api.Models.Enums;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.Accounting.AccountingApi;
using static api.Tests.Integration.Budget.BudgetTests;

namespace api.Tests.Integration.Accounting;

// Archiving rubros: an empty rubro can be hidden from lists and new budgets without losing the
// months where it had a budget. The same rules through REST and MCP.
[Collection(ApiCollection.Name)]
public class ArchiveAccountGroupTests(ApiFactory api)
{
    private static Task<HttpResponseMessage> ArchiveAsync(TestUser user, Guid groupId) =>
        user.Client.PostAsync($"/api/account-group/{groupId}/archive", null);

    private static Task<HttpResponseMessage> UnarchiveAsync(TestUser user, Guid groupId) =>
        user.Client.PostAsync($"/api/account-group/{groupId}/unarchive", null);

    private static async Task<AccountGroupResponseDto> ArchivedGroupAsync(TestUser user, string name = "Gustitos")
    {
        var group = await user.CreateGroupAsync(name, NatureType.Expense);
        var response = await ArchiveAsync(user, group.Id);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadData<AccountGroupResponseDto>();
    }

    private static Task<HttpResponseMessage> ReplicateAsync(TestUser user, int year, int month) =>
        user.Client.PostAsync($"/api/budget/replicate-previous?year={year}&month={month}", null);

    // An expense rubro with one account, which is what takes budgets.
    private static async Task<(AccountGroupResponseDto Group, AccountResponseDto Account)> RubroWithAccountAsync(TestUser user, string name)
    {
        var group = await user.CreateGroupAsync(name, NatureType.Expense);
        var account = await user.CreateAccountAsync(name, NatureType.Expense, group.Id);
        return (group, account);
    }

    // Its account first: only a rubro whose accounts are all archived can be archived.
    private static async Task ArchiveWithAccountAsync(TestUser user, (AccountGroupResponseDto Group, AccountResponseDto Account) rubro)
    {
        Assert.Equal(HttpStatusCode.OK, (await user.Client.PostAsync($"/api/account/{rubro.Account.Id}/archive", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ArchiveAsync(user, rubro.Group.Id)).StatusCode);
    }

    // ---- Archiving and unarchiving ----

    [Fact]
    public async Task Archive_EmptyRubro_IsListedAsArchived()
    {
        var user = await api.CreateUserAsync();

        var archived = await ArchivedGroupAsync(user);

        Assert.True(archived.Archived);
        Assert.True(Assert.Single(await user.GetGroupsAsync()).Archived);
    }

    [Fact]
    public async Task NewRubro_IsNotArchived()
    {
        var user = await api.CreateUserAsync();

        var group = await user.CreateGroupAsync("Alimentos", NatureType.Expense);

        Assert.False(group.Archived);
        Assert.False(Assert.Single(await user.GetGroupsAsync()).Archived);
    }

    [Fact]
    public async Task Unarchive_RestoresRubro()
    {
        var user = await api.CreateUserAsync();
        var group = await ArchivedGroupAsync(user);

        var response = await UnarchiveAsync(user, group.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False((await response.ReadData<AccountGroupResponseDto>()).Archived);
        Assert.False(Assert.Single(await user.GetGroupsAsync()).Archived);
    }

    [Fact]
    public async Task ArchiveAndUnarchive_AreIdempotent()
    {
        var user = await api.CreateUserAsync();
        var group = await ArchivedGroupAsync(user);

        Assert.Equal(HttpStatusCode.OK, (await ArchiveAsync(user, group.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await UnarchiveAsync(user, group.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await UnarchiveAsync(user, group.Id)).StatusCode);
        Assert.False(Assert.Single(await user.GetGroupsAsync()).Archived);
    }

    [Fact]
    public async Task Archive_RubroWithAccounts_Returns400()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync("Alimentos", NatureType.Expense);
        await user.CreateAccountAsync("Carnicería", NatureType.Expense, group.Id);

        var response = await ArchiveAsync(user, group.Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(Assert.Single(await user.GetGroupsAsync()).Archived);
    }

    [Fact]
    public async Task Archive_RubroWhoseAccountsHaveBudgets_IsAllowed()
    {
        var user = await api.CreateUserAsync();
        var treats = await RubroWithAccountAsync(user, "Gustitos");
        await UpsertAsync(user, Item(treats.Account.Id, 2026, 10, 445_000));

        await ArchiveWithAccountAsync(user, treats);
    }

    [Fact]
    public async Task ArchiveAndUnarchive_RubroOfAnotherUser_Return404()
    {
        var owner = await api.CreateUserAsync();
        var other = await api.CreateUserAsync();
        var active = await owner.CreateGroupAsync("Alimentos", NatureType.Expense);
        var archived = await ArchivedGroupAsync(owner);

        Assert.Equal(HttpStatusCode.NotFound, (await ArchiveAsync(other, active.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await UnarchiveAsync(other, archived.Id)).StatusCode);

        var groups = await owner.GetGroupsAsync();
        Assert.False(groups.Single(g => g.Id == active.Id).Archived);
        Assert.True(groups.Single(g => g.Id == archived.Id).Archived);
    }

    [Fact]
    public async Task Archive_UnknownRubro_Returns404()
    {
        var user = await api.CreateUserAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await ArchiveAsync(user, Guid.NewGuid())).StatusCode);
    }

    [Fact]
    public async Task Archive_Anonymous_Returns401()
    {
        var anonymous = api.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync($"/api/account-group/{Guid.NewGuid()}/archive", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync($"/api/account-group/{Guid.NewGuid()}/unarchive", null)).StatusCode);
    }

    // ---- What an archived rubro doesn't take ----

    [Fact]
    public async Task CreateAccount_InArchivedRubro_Returns400()
    {
        var user = await api.CreateUserAsync();
        var group = await ArchivedGroupAsync(user);

        var response = await user.Client.PostJson("/api/account", new { name = "Helado", nature = NatureType.Expense, groupId = group.Id });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await user.GetAccountsAsync());
    }

    [Fact]
    public async Task CreateAccount_WithoutRubro_NamedLikeArchivedOne_Returns400()
    {
        var user = await api.CreateUserAsync();
        await ArchivedGroupAsync(user, "Gustitos");

        var response = await user.Client.PostJson("/api/account", new { name = "gustitos", nature = NatureType.Expense });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await user.GetAccountsAsync());
        Assert.Single(await user.GetGroupsAsync());
    }

    [Fact]
    public async Task CreateRubro_NamedLikeArchivedOne_ReturnsConflict()
    {
        var user = await api.CreateUserAsync();
        await ArchivedGroupAsync(user, "Gustitos");

        var response = await user.Client.PostJson("/api/account-group", new { name = "Gustitos", nature = NatureType.Expense });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task MoveAccount_IntoArchivedRubro_Returns400()
    {
        var user = await api.CreateUserAsync();
        var food = await user.CreateGroupAsync("Alimentos", NatureType.Expense);
        var account = await user.CreateAccountAsync("Carnicería", NatureType.Expense, food.Id);
        var archived = await ArchivedGroupAsync(user);

        var response = await user.Client.PutAsJsonAsync($"/api/account/{account.Id}", new { name = "Carnicería", groupId = archived.Id }, Json.Options);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(food.Id, Assert.Single(await user.GetAccountsAsync()).GroupId);
    }

    [Fact]
    public async Task Merge_IntoArchivedRubro_Returns400()
    {
        var user = await api.CreateUserAsync();
        var food = await user.CreateGroupAsync("Alimentos", NatureType.Expense);
        await user.CreateAccountAsync("Carnicería", NatureType.Expense, food.Id);
        var archived = await ArchivedGroupAsync(user);

        var response = await user.Client.PostJson($"/api/account-group/{food.Id}/merge", new { targetGroupId = archived.Id });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(2, (await user.GetGroupsAsync()).Count);
        Assert.Equal(food.Id, Assert.Single(await user.GetAccountsAsync()).GroupId);
    }

    [Fact]
    public async Task Merge_ArchivedRubroIntoActiveOne_MovesItsBudgets()
    {
        var user = await api.CreateUserAsync();
        var treats = await RubroWithAccountAsync(user, "Gustitos");
        await UpsertAsync(user, Item(treats.Account.Id, 2026, 10, 445_000));
        await ArchiveWithAccountAsync(user, treats);
        var food = await user.CreateGroupAsync("Alimentos", NatureType.Expense);

        var response = await user.Client.PostJson($"/api/account-group/{treats.Group.Id}/merge", new { targetGroupId = food.Id });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var budget = Assert.Single(await GetBudgetsAsync(user, 2026, 10));
        Assert.Equal((treats.Account.Id, food.Id), (budget.AccountId, budget.GroupId));
        Assert.Equal(445_000m, budget.Amount);
    }

    [Fact]
    public async Task Budget_AccountOfArchivedRubro_Returns400AndSavesNothing()
    {
        var user = await api.CreateUserAsync();
        var food = await RubroWithAccountAsync(user, "Alimentos");
        var treats = await RubroWithAccountAsync(user, "Gustitos");
        await ArchiveWithAccountAsync(user, treats);

        var response = await UpsertAsync(user, Item(food.Account.Id, 2026, 12, 100), Item(treats.Account.Id, 2026, 12, 50));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await GetBudgetsAsync(user, 2026, 12));
    }

    [Fact]
    public async Task Budget_ArchivedRubro_CantChangeAPastMonthEither()
    {
        var user = await api.CreateUserAsync();
        var treats = await RubroWithAccountAsync(user, "Gustitos");
        await UpsertAsync(user, Item(treats.Account.Id, 2026, 10, 445_000));
        await ArchiveWithAccountAsync(user, treats);

        var response = await UpsertAsync(user, Item(treats.Account.Id, 2026, 10, 1));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(445_000m, Assert.Single(await GetBudgetsAsync(user, 2026, 10)).Amount);
    }

    [Fact]
    public async Task Budget_AfterUnarchive_IsAccepted()
    {
        var user = await api.CreateUserAsync();
        var treats = await RubroWithAccountAsync(user, "Gustitos");
        await ArchiveWithAccountAsync(user, treats);
        await UnarchiveAsync(user, treats.Group.Id);
        await user.Client.PostAsync($"/api/account/{treats.Account.Id}/unarchive", null);

        var response = await UpsertAsync(user, Item(treats.Account.Id, 2026, 12, 50));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(50m, Assert.Single(await GetBudgetsAsync(user, 2026, 12)).Amount);
    }

    // ---- Past months ----

    [Fact]
    public async Task PastMonth_StillShowsArchivedRubroBudget()
    {
        var user = await api.CreateUserAsync();
        var treats = await RubroWithAccountAsync(user, "Gustitos");
        await UpsertAsync(user, Item(treats.Account.Id, 2026, 10, 445_000));

        await ArchiveWithAccountAsync(user, treats);

        var budget = Assert.Single(await GetBudgetsAsync(user, 2026, 10));
        Assert.Equal("Gustitos", budget.GroupName);
        Assert.Equal(445_000m, budget.Amount);
        var summary = await (await user.Client.GetAsync("/api/budget/summary?year=2026&month=10")).ReadData<List<BudgetSummaryItemDto>>();
        Assert.Equal(445_000m, Assert.Single(summary).BudgetedAmount);
    }

    // ---- Replicating the previous month ----

    [Fact]
    public async Task Replicate_SkipsArchivedRubros()
    {
        var user = await api.CreateUserAsync();
        var food = await RubroWithAccountAsync(user, "Alimentos");
        var treats = await RubroWithAccountAsync(user, "Gustitos");
        await UpsertAsync(user, Item(food.Account.Id, 2026, 11, 300), Item(treats.Account.Id, 2026, 11, 445_000));
        await ArchiveWithAccountAsync(user, treats);

        var response = await ReplicateAsync(user, 2026, 12);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var budget = Assert.Single(await GetBudgetsAsync(user, 2026, 12));
        Assert.Equal(food.Group.Id, budget.GroupId);
        Assert.Equal(300m, budget.Amount);
        Assert.Equal(2, (await GetBudgetsAsync(user, 2026, 11)).Count);
    }

    [Fact]
    public async Task Replicate_OnlyArchivedRubrosInPreviousMonth_Returns400()
    {
        var user = await api.CreateUserAsync();
        var treats = await RubroWithAccountAsync(user, "Gustitos");
        await UpsertAsync(user, Item(treats.Account.Id, 2026, 11, 445_000));
        await ArchiveWithAccountAsync(user, treats);

        var response = await ReplicateAsync(user, 2026, 12);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await GetBudgetsAsync(user, 2026, 12));
    }

    // ---- MCP ----

    [Fact]
    public async Task Mcp_ArchiveAndUnarchive_AndListShowsTheFlag()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync("Gustitos", NatureType.Expense);
        using var mcp = new McpSession(api, user.Id);

        var archived = Assert.IsType<AccountGroupResponseDto>(await mcp.Groups.ArchiveAccountGroup(group.Id));
        Assert.True(archived.Archived);
        Assert.True(Assert.Single(await mcp.Groups.ListAccountGroups()).Archived);

        var restored = Assert.IsType<AccountGroupResponseDto>(await mcp.Groups.ArchiveAccountGroup(group.Id, archived: false));
        Assert.False(restored.Archived);
        Assert.False(Assert.Single(await mcp.Groups.ListAccountGroups()).Archived);
    }

    [Fact]
    public async Task Mcp_ArchiveRubroWithAccounts_IsRejectedLikeRest()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync("Alimentos", NatureType.Expense);
        await user.CreateAccountAsync("Carnicería", NatureType.Expense, group.Id);
        using var mcp = new McpSession(api, user.Id);

        var result = await mcp.Groups.ArchiveAccountGroup(group.Id);

        Assert.StartsWith("Validation error:", Assert.IsType<string>(result));
        Assert.False(Assert.Single(await user.GetGroupsAsync()).Archived);
    }

    [Fact]
    public async Task Mcp_ArchiveRubroOfAnotherUser_ReturnsNotFound()
    {
        var owner = await api.CreateUserAsync();
        var other = await api.CreateUserAsync();
        var group = await owner.CreateGroupAsync("Gustitos", NatureType.Expense);
        using var mcp = new McpSession(api, other.Id);

        var result = await mcp.Groups.ArchiveAccountGroup(group.Id);

        Assert.StartsWith("Not found:", Assert.IsType<string>(result));
        Assert.False(Assert.Single(await owner.GetGroupsAsync()).Archived);
    }

    [Fact]
    public async Task Mcp_CreateAccountAndBudgetInArchivedRubro_AreRejected()
    {
        var user = await api.CreateUserAsync();
        var treats = await RubroWithAccountAsync(user, "Gustitos");
        await ArchiveWithAccountAsync(user, treats);
        using var mcp = new McpSession(api, user.Id);

        var account = await mcp.Entries.CreateAccount("Helado", NatureType.Expense, treats.Group.Id);
        var budget = await mcp.Budgets.SetBudgets(2026, 12, [new BudgetInput { AccountId = treats.Account.Id, Amount = 10 }]);

        Assert.StartsWith("Validation error:", Assert.IsType<string>(account));
        Assert.StartsWith("Validation error:", Assert.IsType<string>(budget));
        Assert.Single(await user.GetAccountsAsync());
        Assert.Empty(await GetBudgetsAsync(user, 2026, 12));
    }

    [Fact]
    public async Task Mcp_Replicate_SkipsArchivedRubros()
    {
        var user = await api.CreateUserAsync();
        var food = await RubroWithAccountAsync(user, "Alimentos");
        var treats = await RubroWithAccountAsync(user, "Gustitos");
        await UpsertAsync(user, Item(food.Account.Id, 2026, 11, 300), Item(treats.Account.Id, 2026, 11, 445_000));
        await ArchiveWithAccountAsync(user, treats);
        using var mcp = new McpSession(api, user.Id);

        var result = Assert.IsType<List<BudgetResponseDto>>(await mcp.Budgets.ReplicatePreviousBudget(2026, 12));

        Assert.Equal(food.Group.Id, Assert.Single(result).GroupId);
    }
}
