using System.Net;
using api.DTOs;
using api.Models.Enums;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.Accounting.AccountingApi;

namespace api.Tests.Integration.Accounting;

// The MCP tools for rubros and for moving accounts, and their parity with REST.
[Collection(ApiCollection.Name)]
public class AccountGroupMcpTests(ApiFactory api)
{
    [Fact]
    public async Task CreateAccountGroupThenAccount_PutsAccountInRubro()
    {
        var user = await api.CreateUserAsync();
        using var mcp = new McpSession(api, user.Id);

        var group = Assert.IsType<AccountGroupResponseDto>(await mcp.Groups.CreateAccountGroup("Alimentos", NatureType.Expense));
        var account = Assert.IsType<AccountResponseDto>(await mcp.Entries.CreateAccount("Carnicería", NatureType.Expense, group.Id));

        Assert.Equal(group.Id, account.GroupId);
        var listed = Assert.Single(await mcp.Groups.ListAccountGroups());
        Assert.Equal(1, listed.AccountCount);
    }

    [Fact]
    public async Task ListAccountGroups_ReturnsOnlyOwnRubros()
    {
        var a = await api.CreateUserAsync();
        var b = await api.CreateUserAsync();
        await b.CreateGroupAsync("Solo B", NatureType.Expense);
        using var mcp = new McpSession(api, a.Id);

        Assert.Empty(await mcp.Groups.ListAccountGroups());
    }

    [Fact]
    public async Task CreateAccount_RubroOfOtherNature_RejectedByBothRestAndMcp()
    {
        var user = await api.CreateUserAsync();
        var assets = await user.CreateGroupAsync("Bancos", NatureType.Asset);
        using var mcp = new McpSession(api, user.Id);

        var viaMcp = await mcp.Entries.CreateAccount("Carnicería", NatureType.Expense, assets.Id);
        var viaRest = await user.Client.PostJson("/api/account", new { name = "Carnicería", nature = NatureType.Expense, groupId = assets.Id });

        Assert.StartsWith("Validation error:", Assert.IsType<string>(viaMcp));
        Assert.Equal(HttpStatusCode.BadRequest, viaRest.StatusCode);
        Assert.Empty(await user.GetAccountsAsync());
    }

    [Fact]
    public async Task CreateAccount_RubroOfAnotherUser_ReturnsNotFound()
    {
        var owner = await api.CreateUserAsync();
        var other = await api.CreateUserAsync();
        var group = await owner.CreateGroupAsync("Alimentos", NatureType.Expense);
        using var mcp = new McpSession(api, other.Id);

        var result = await mcp.Entries.CreateAccount("Carnicería", NatureType.Expense, group.Id);

        Assert.StartsWith("Not found:", Assert.IsType<string>(result));
        Assert.Empty(await other.GetAccountsAsync());
    }

    [Fact]
    public async Task CreateAccountGroup_Duplicate_ReturnsConflict()
    {
        var user = await api.CreateUserAsync();
        await user.CreateGroupAsync("Alimentos", NatureType.Expense);
        using var mcp = new McpSession(api, user.Id);

        var result = await mcp.Groups.CreateAccountGroup("alimentos", NatureType.Expense);

        Assert.StartsWith("Conflict:", Assert.IsType<string>(result));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public async Task CreateAccountGroup_EmptyName_ReturnsValidationError(string? name)
    {
        var user = await api.CreateUserAsync();
        using var mcp = new McpSession(api, user.Id);

        var result = await mcp.Groups.CreateAccountGroup(name!, NatureType.Expense);

        Assert.StartsWith("Validation error:", Assert.IsType<string>(result));
        Assert.Empty(await user.GetGroupsAsync());
    }

    [Fact]
    public async Task UpdateAccount_MovesAccountToAnotherRubro()
    {
        var user = await api.CreateUserAsync();
        var account = await user.CreateAccountAsync("Carnicería", NatureType.Expense);
        var food = await user.CreateGroupAsync("Alimentos", NatureType.Expense);
        using var mcp = new McpSession(api, user.Id);

        var result = await mcp.Entries.UpdateAccount(account.Id, "Carnicería", food.Id);

        Assert.Equal(food.Id, Assert.IsType<AccountResponseDto>(result).GroupId);
        Assert.Equal(food.Id, Assert.Single(await user.GetAccountsAsync()).GroupId);
    }

    [Fact]
    public async Task UpdateAccount_AccountOfAnotherUser_ReturnsNotFound()
    {
        var owner = await api.CreateUserAsync();
        var attacker = await api.CreateUserAsync();
        var account = await owner.CreateAccountAsync("Carnicería", NatureType.Expense);
        var group = await attacker.CreateGroupAsync("Mío", NatureType.Expense);
        using var mcp = new McpSession(api, attacker.Id);

        var result = await mcp.Entries.UpdateAccount(account.Id, "Hackeada", group.Id);

        Assert.StartsWith("Not found:", Assert.IsType<string>(result));
        Assert.Equal("Carnicería", Assert.Single(await owner.GetAccountsAsync()).Name);
    }

    [Fact]
    public async Task UpdateAccountGroup_RenamesIt()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync("Alimentos", NatureType.Expense);
        using var mcp = new McpSession(api, user.Id);

        var result = await mcp.Groups.UpdateAccountGroup(group.Id, "Comida");

        Assert.Equal("Comida", Assert.IsType<AccountGroupResponseDto>(result).Name);
    }

    [Fact]
    public async Task MergeAccountGroups_MovesAccountsAndDeletesSource()
    {
        var user = await api.CreateUserAsync();
        var butcher = await user.CreateAccountAsync("Carnicería", NatureType.Expense);
        var food = await user.CreateGroupAsync("Alimentos", NatureType.Expense);
        using var mcp = new McpSession(api, user.Id);

        var result = await mcp.Groups.MergeAccountGroups(butcher.GroupId!.Value, food.Id);

        Assert.Equal(1, Assert.IsType<AccountGroupResponseDto>(result).AccountCount);
        Assert.Equal(food.Id, Assert.Single(await user.GetGroupsAsync()).Id);
    }

    [Fact]
    public async Task MergeAccountGroups_DifferentNature_RejectedByBothRestAndMcp()
    {
        var user = await api.CreateUserAsync();
        var expense = await user.CreateGroupAsync("Varios", NatureType.Expense);
        var income = await user.CreateGroupAsync("Varios", NatureType.Income);
        using var mcp = new McpSession(api, user.Id);

        var viaMcp = await mcp.Groups.MergeAccountGroups(expense.Id, income.Id);
        var viaRest = await user.Client.PostJson($"/api/account-group/{expense.Id}/merge", new { targetGroupId = income.Id });

        Assert.StartsWith("Validation error:", Assert.IsType<string>(viaMcp));
        Assert.Equal(HttpStatusCode.BadRequest, viaRest.StatusCode);
        Assert.Equal(2, (await user.GetGroupsAsync()).Count);
    }

    [Fact]
    public async Task DeleteAccountGroup_WithAccounts_ReturnsConflict_AndEmptyOneIsDeleted()
    {
        var user = await api.CreateUserAsync();
        var account = await user.CreateAccountAsync("Carnicería", NatureType.Expense);
        var empty = await user.CreateGroupAsync("Vacío", NatureType.Expense);
        using var mcp = new McpSession(api, user.Id);

        var withAccounts = await mcp.Groups.DeleteAccountGroup(account.GroupId!.Value);
        var deleted = await mcp.Groups.DeleteAccountGroup(empty.Id);
        var missing = await mcp.Groups.DeleteAccountGroup(Guid.NewGuid());

        Assert.StartsWith("Conflict:", withAccounts);
        Assert.Equal("Rubro deleted.", deleted);
        Assert.StartsWith("Not found:", missing);
        Assert.Single(await user.GetGroupsAsync());
    }
}
