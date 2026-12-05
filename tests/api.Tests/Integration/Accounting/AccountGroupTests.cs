using System.Net;
using System.Net.Http.Json;
using api.DTOs;
using api.Migrations;
using api.Models;
using api.Models.Enums;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static api.Tests.Integration.Accounting.AccountingApi;

namespace api.Tests.Integration.Accounting;

// Rubros (account groups): every account belongs to one rubro of its own nature.
[Collection(ApiCollection.Name)]
public class AccountGroupTests(ApiFactory api)
{
    private static Task<HttpResponseMessage> PutAccountAsync(TestUser user, Guid accountId, string name, Guid groupId) =>
        user.Client.PutAsJsonAsync($"/api/account/{accountId}", new { name, groupId }, Json.Options);

    private static Task<HttpResponseMessage> MergeAsync(TestUser user, Guid sourceId, Guid targetId) =>
        user.Client.PostJson($"/api/account-group/{sourceId}/merge", new { targetGroupId = targetId });

    // ---- Creating accounts ----

    [Fact]
    public async Task PostAccount_WithGroup_PutsAccountInIt()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync("Alimentos", NatureType.Expense);

        var account = await user.CreateAccountAsync("Carnicería", NatureType.Expense, group.Id);

        Assert.Equal(group.Id, account.GroupId);
        Assert.Equal("Alimentos", account.GroupName);
        var listed = Assert.Single(await user.GetAccountsAsync());
        Assert.Equal(group.Id, listed.GroupId);
        Assert.Equal("Alimentos", listed.GroupName);
    }

    [Fact]
    public async Task PostAccount_WithoutGroup_CreatesRubroOfSameName()
    {
        var user = await api.CreateUserAsync();

        var account = await user.CreateAccountAsync("Supermercado", NatureType.Expense);

        var group = Assert.Single(await user.GetGroupsAsync());
        Assert.Equal(group.Id, account.GroupId);
        Assert.Equal("Supermercado", group.Name);
        Assert.Equal(NatureType.Expense, group.Nature);
        Assert.Equal(1, group.AccountCount);
    }

    [Fact]
    public async Task PostAccount_WithoutGroup_ReusesRubroOfSameNameAndNature()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync("alimentos", NatureType.Expense);

        var account = await user.CreateAccountAsync("Alimentos", NatureType.Expense);

        Assert.Equal(group.Id, account.GroupId);
        Assert.Single(await user.GetGroupsAsync());
    }

    [Fact]
    public async Task PostAccount_GroupOfOtherNature_Returns400()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync("Bancos", NatureType.Asset);

        var response = await user.Client.PostJson("/api/account", new { name = "Carnicería", nature = NatureType.Expense, groupId = group.Id });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await user.GetAccountsAsync());
    }

    [Fact]
    public async Task PostAccount_GroupOfAnotherUser_Returns404()
    {
        var owner = await api.CreateUserAsync();
        var other = await api.CreateUserAsync();
        var group = await owner.CreateGroupAsync("Alimentos", NatureType.Expense);

        var response = await other.Client.PostJson("/api/account", new { name = "Carnicería", nature = NatureType.Expense, groupId = group.Id });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await other.GetAccountsAsync());
        Assert.Equal(0, Assert.Single(await owner.GetGroupsAsync()).AccountCount);
    }

    [Fact]
    public async Task PostAccount_UnknownGroup_Returns404()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.PostJson("/api/account", new { name = "Carnicería", nature = NatureType.Expense, groupId = Guid.NewGuid() });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await user.GetAccountsAsync());
    }

    // ---- Creating, listing and renaming rubros ----

    [Fact]
    public async Task PostGroup_Valid_CreatesEmptyTrimmedRubro()
    {
        var user = await api.CreateUserAsync();

        var group = await user.CreateGroupAsync("  Alimentos  ", NatureType.Expense);

        Assert.Equal("Alimentos", group.Name);
        Assert.Equal(0, group.AccountCount);
        Assert.Equal(0m, group.Balance);
        Assert.Equal(group.Id, Assert.Single(await user.GetGroupsAsync()).Id);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task PostGroup_EmptyName_Returns400(string? name)
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.PostJson("/api/account-group", new { name, nature = NatureType.Expense });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await user.GetGroupsAsync());
    }

    [Fact]
    public async Task PostGroup_NameOf100Chars_IsAcceptedAnd101Returns400()
    {
        var user = await api.CreateUserAsync();

        var ok = await user.Client.PostJson("/api/account-group", new { name = new string('a', 100), nature = NatureType.Expense });
        var tooLong = await user.Client.PostJson("/api/account-group", new { name = new string('b', 101), nature = NatureType.Expense });

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Single(await user.GetGroupsAsync());
    }

    [Fact]
    public async Task PostGroup_UnknownNature_Returns400()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.PostJson("/api/account-group", new { name = "Alimentos", nature = "Gastos" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PostGroup_DuplicateNameSameNature_Returns409()
    {
        var user = await api.CreateUserAsync();
        await user.CreateGroupAsync("Alimentos", NatureType.Expense);

        var response = await user.Client.PostJson("/api/account-group", new { name = "ALIMENTOS", nature = NatureType.Expense });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Single(await user.GetGroupsAsync());
    }

    [Fact]
    public async Task PostGroup_SameNameOtherNatureOrOtherUser_IsAccepted()
    {
        var a = await api.CreateUserAsync();
        var b = await api.CreateUserAsync();
        await a.CreateGroupAsync("Varios", NatureType.Expense);

        await a.CreateGroupAsync("Varios", NatureType.Income);
        await b.CreateGroupAsync("Varios", NatureType.Expense);

        Assert.Equal(2, (await a.GetGroupsAsync()).Count);
        Assert.Single(await b.GetGroupsAsync());
    }

    [Fact]
    public async Task GetGroups_SumsTheBalancesOfTheirAccounts()
    {
        var user = await api.CreateUserAsync();
        var food = await user.CreateGroupAsync("Alimentos", NatureType.Expense);
        var butcher = await user.CreateAccountAsync("Carnicería", NatureType.Expense, food.Id);
        var greengrocer = await user.CreateAccountAsync("Verdulería", NatureType.Expense, food.Id);
        var cash = await user.CreateAccountAsync("Caja", NatureType.Asset);
        await user.CreateEntryAsync(Utc(2026, 3, 5), Dr(butcher.Id, 100), Dr(greengrocer.Id, 30), Cr(cash.Id, 130));

        var groups = await user.GetGroupsAsync();

        var listed = groups.Single(g => g.Id == food.Id);
        Assert.Equal(130m, listed.Balance);
        Assert.Equal(2, listed.AccountCount);
    }

    [Fact]
    public async Task GetGroups_OnlyReturnsOwnRubros()
    {
        var a = await api.CreateUserAsync();
        var b = await api.CreateUserAsync();
        await a.CreateGroupAsync("Solo A", NatureType.Expense);

        Assert.Empty(await b.GetGroupsAsync());
    }

    [Fact]
    public async Task PutGroup_Valid_RenamesIt()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync("Alimentos", NatureType.Expense);
        await user.CreateAccountAsync("Carnicería", NatureType.Expense, group.Id);

        var response = await user.Client.PutAsJsonAsync($"/api/account-group/{group.Id}", new { name = "Comida" }, Json.Options);

        Assert.Equal("Comida", (await response.ReadData<AccountGroupResponseDto>()).Name);
        Assert.Equal("Comida", Assert.Single(await user.GetAccountsAsync()).GroupName);
    }

    [Fact]
    public async Task PutGroup_ChangingOnlyCase_IsAccepted()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync("alimentos", NatureType.Expense);

        var response = await user.Client.PutAsJsonAsync($"/api/account-group/{group.Id}", new { name = "Alimentos" }, Json.Options);

        Assert.Equal("Alimentos", (await response.ReadData<AccountGroupResponseDto>()).Name);
    }

    [Fact]
    public async Task PutGroup_NameOfAnotherRubro_Returns409()
    {
        var user = await api.CreateUserAsync();
        await user.CreateGroupAsync("Alimentos", NatureType.Expense);
        var other = await user.CreateGroupAsync("Transporte", NatureType.Expense);

        var response = await user.Client.PutAsJsonAsync($"/api/account-group/{other.Id}", new { name = "alimentos" }, Json.Options);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task PutGroup_RubroOfAnotherUser_Returns404()
    {
        var owner = await api.CreateUserAsync();
        var other = await api.CreateUserAsync();
        var group = await owner.CreateGroupAsync("Alimentos", NatureType.Expense);

        var response = await other.Client.PutAsJsonAsync($"/api/account-group/{group.Id}", new { name = "Hackeado" }, Json.Options);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("Alimentos", Assert.Single(await owner.GetGroupsAsync()).Name);
    }

    // ---- Deleting rubros ----

    [Fact]
    public async Task DeleteGroup_Empty_DeletesIt()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync("Alimentos", NatureType.Expense);

        var response = await user.Client.DeleteAsync($"/api/account-group/{group.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await user.GetGroupsAsync());
    }

    [Fact]
    public async Task DeleteGroup_WithAccounts_Returns409()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync("Alimentos", NatureType.Expense);
        await user.CreateAccountAsync("Carnicería", NatureType.Expense, group.Id);

        var response = await user.Client.DeleteAsync($"/api/account-group/{group.Id}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Single(await user.GetGroupsAsync());
    }

    [Fact]
    public async Task DeleteGroup_RubroOfAnotherUser_Returns404()
    {
        var owner = await api.CreateUserAsync();
        var other = await api.CreateUserAsync();
        var group = await owner.CreateGroupAsync("Alimentos", NatureType.Expense);

        var response = await other.Client.DeleteAsync($"/api/account-group/{group.Id}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Single(await owner.GetGroupsAsync());
    }

    // ---- Merging rubros ----

    [Fact]
    public async Task Merge_MovesAccountsAndDeletesSource()
    {
        var user = await api.CreateUserAsync();
        var butcher = await user.CreateAccountAsync("Carnicería", NatureType.Expense);
        var food = await user.CreateGroupAsync("Alimentos", NatureType.Expense);
        var cash = await user.CreateAccountAsync("Caja", NatureType.Asset);
        await user.CreateEntryAsync(Utc(2026, 3, 5), Dr(butcher.Id, 80), Cr(cash.Id, 80));

        var response = await MergeAsync(user, butcher.GroupId!.Value, food.Id);

        var merged = await response.ReadData<AccountGroupResponseDto>();
        Assert.Equal(food.Id, merged.Id);
        Assert.Equal(1, merged.AccountCount);
        Assert.Equal(80m, merged.Balance);
        var account = (await user.GetAccountsAsync()).Single(a => a.Id == butcher.Id);
        Assert.Equal(food.Id, account.GroupId);
        Assert.Equal(80m, account.Balance);
        Assert.DoesNotContain(await user.GetGroupsAsync(), g => g.Id == butcher.GroupId);
    }

    [Fact]
    public async Task Merge_IntoItself_Returns400()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync("Alimentos", NatureType.Expense);

        var response = await MergeAsync(user, group.Id, group.Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Single(await user.GetGroupsAsync());
    }

    [Fact]
    public async Task Merge_RubrosOfDifferentNature_Returns400()
    {
        var user = await api.CreateUserAsync();
        var expense = await user.CreateGroupAsync("Varios", NatureType.Expense);
        var income = await user.CreateGroupAsync("Varios", NatureType.Income);

        var response = await MergeAsync(user, expense.Id, income.Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(2, (await user.GetGroupsAsync()).Count);
    }

    [Fact]
    public async Task Merge_IntoRubroOfAnotherUser_Returns404AndChangesNothing()
    {
        var owner = await api.CreateUserAsync();
        var attacker = await api.CreateUserAsync();
        var target = await owner.CreateGroupAsync("Alimentos", NatureType.Expense);
        var account = await attacker.CreateAccountAsync("Carnicería", NatureType.Expense);

        var response = await MergeAsync(attacker, account.GroupId!.Value, target.Id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(account.GroupId, Assert.Single(await attacker.GetAccountsAsync()).GroupId);
        Assert.Equal(0, Assert.Single(await owner.GetGroupsAsync()).AccountCount);
    }

    [Fact]
    public async Task Merge_SourceOfAnotherUser_Returns404AndChangesNothing()
    {
        var owner = await api.CreateUserAsync();
        var attacker = await api.CreateUserAsync();
        var account = await owner.CreateAccountAsync("Carnicería", NatureType.Expense);
        var target = await attacker.CreateGroupAsync("Alimentos", NatureType.Expense);

        var response = await MergeAsync(attacker, account.GroupId!.Value, target.Id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(account.GroupId, Assert.Single(await owner.GetAccountsAsync()).GroupId);
    }

    // ---- Renaming and moving accounts ----

    [Fact]
    public async Task PutAccount_MovesToRubroAndRenames_KeepingBalanceAndEntries()
    {
        var user = await api.CreateUserAsync();
        var food = await user.CreateAccountAsync("Alimentos", NatureType.Expense);
        var cash = await user.CreateAccountAsync("Caja", NatureType.Asset);
        await user.CreateEntryAsync(Utc(2026, 3, 5), Dr(food.Id, 50), Cr(cash.Id, 50));
        var other = await user.CreateGroupAsync("Comida", NatureType.Expense);

        var response = await PutAccountAsync(user, food.Id, "Alimentos varios", other.Id);

        var updated = await response.ReadData<AccountResponseDto>();
        Assert.Equal("Alimentos varios", updated.Name);
        Assert.Equal(other.Id, updated.GroupId);
        var listed = (await user.GetAccountsAsync()).Single(a => a.Id == food.Id);
        Assert.Equal("Alimentos varios", listed.Name);
        Assert.Equal(other.Id, listed.GroupId);
        Assert.Equal(50m, listed.Balance);
        // The old rubro stays, now empty
        Assert.Equal(0, (await user.GetGroupsAsync()).Single(g => g.Id == food.GroupId).AccountCount);
    }

    [Fact]
    public async Task PutAccount_RubroOfOtherNature_Returns400()
    {
        var user = await api.CreateUserAsync();
        var account = await user.CreateAccountAsync("Carnicería", NatureType.Expense);
        var assets = await user.CreateGroupAsync("Bancos", NatureType.Asset);

        var response = await PutAccountAsync(user, account.Id, "Carnicería", assets.Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(account.GroupId, Assert.Single(await user.GetAccountsAsync()).GroupId);
    }

    [Fact]
    public async Task PutAccount_NameOfAnotherAccount_Returns409()
    {
        var user = await api.CreateUserAsync();
        await user.CreateAccountAsync("Carnicería", NatureType.Expense);
        var other = await user.CreateAccountAsync("Verdulería", NatureType.Expense);

        var response = await PutAccountAsync(user, other.Id, "CARNICERÍA", other.GroupId!.Value);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task PutAccount_EmptyName_Returns400(string name)
    {
        var user = await api.CreateUserAsync();
        var account = await user.CreateAccountAsync("Carnicería", NatureType.Expense);

        var response = await PutAccountAsync(user, account.Id, name, account.GroupId!.Value);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Carnicería", Assert.Single(await user.GetAccountsAsync()).Name);
    }

    [Fact]
    public async Task PutAccount_AccountOfAnotherUser_Returns404()
    {
        var owner = await api.CreateUserAsync();
        var attacker = await api.CreateUserAsync();
        var account = await owner.CreateAccountAsync("Carnicería", NatureType.Expense);
        var attackerGroup = await attacker.CreateGroupAsync("Mío", NatureType.Expense);

        var response = await PutAccountAsync(attacker, account.Id, "Hackeada", attackerGroup.Id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var listed = Assert.Single(await owner.GetAccountsAsync());
        Assert.Equal("Carnicería", listed.Name);
        Assert.Equal(account.GroupId, listed.GroupId);
    }

    [Fact]
    public async Task PutAccount_IntoRubroOfAnotherUser_Returns404()
    {
        var owner = await api.CreateUserAsync();
        var attacker = await api.CreateUserAsync();
        var ownerGroup = await owner.CreateGroupAsync("Alimentos", NatureType.Expense);
        var account = await attacker.CreateAccountAsync("Carnicería", NatureType.Expense);

        var response = await PutAccountAsync(attacker, account.Id, "Carnicería", ownerGroup.Id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, Assert.Single(await owner.GetGroupsAsync()).AccountCount);
    }

    [Fact]
    public async Task PutAccount_RenameRetainedEarnings_Returns400ButMovingIsAllowed()
    {
        var user = await api.CreateUserAsync();
        var retained = await user.CreateAccountAsync("Resultados Anteriores", NatureType.Equity);
        var equity = await user.CreateGroupAsync("Patrimonio", NatureType.Equity);

        var rename = await PutAccountAsync(user, retained.Id, "Otro nombre", retained.GroupId!.Value);
        var move = await PutAccountAsync(user, retained.Id, "Resultados Anteriores", equity.Id);

        Assert.Equal(HttpStatusCode.BadRequest, rename.StatusCode);
        Assert.Equal(equity.Id, (await move.ReadData<AccountResponseDto>()).GroupId);
    }

    // ---- Month closing and migration ----

    [Fact]
    public async Task CloseMonth_CreatesRetainedEarningsInItsOwnRubro()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(InPreviousMonth(1), Dr(chart.Cash.Id, 1000), Cr(chart.Salary.Id, 1000));

        var response = await user.Client.PostAsync("/api/entry/close-month", null);

        Assert.True(response.IsSuccessStatusCode);
        var retained = (await user.GetAccountsAsync()).Single(a => a.Name == "Resultados Anteriores");
        Assert.Equal("Resultados Anteriores", retained.GroupName);
        Assert.Equal(NatureType.Equity, (await user.GetGroupsAsync()).Single(g => g.Id == retained.GroupId).Nature);
    }

    [Fact]
    public async Task Backfill_GivesEachAccountWithoutRubroOneOfItsOwn_AndCanRunAgain()
    {
        var user = await api.CreateUserAsync();
        var withRubro = await user.CreateAccountAsync("Carnicería", NatureType.Expense);
        var legacyId = Guid.NewGuid();
        await using (var db = api.CreateDbContext())
        {
            // An account as old code left it: no rubro.
            db.Accounts.Add(new Account { Id = legacyId, UserId = user.Id, Name = "Supermercado", Nature = NatureType.Expense, Balance = 12m });
            await db.SaveChangesAsync();

            await db.Database.ExecuteSqlRawAsync(AddAccountGroups.BackfillSql);
            await db.Database.ExecuteSqlRawAsync(AddAccountGroups.BackfillSql);
        }

        var accounts = await user.GetAccountsAsync();
        var legacy = accounts.Single(a => a.Id == legacyId);
        Assert.Equal(legacyId, legacy.GroupId);
        Assert.Equal("Supermercado", legacy.GroupName);
        Assert.Equal(12m, legacy.Balance);
        Assert.Equal(withRubro.GroupId, accounts.Single(a => a.Id == withRubro.Id).GroupId);
        var groups = await user.GetGroupsAsync();
        Assert.Equal(2, groups.Count);
        Assert.Equal(NatureType.Expense, groups.Single(g => g.Id == legacyId).Nature);
    }

    // ---- Auth ----

    [Fact]
    public async Task Endpoints_WithoutToken_Return401()
    {
        var anonymous = api.CreateClient();
        var id = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/account-group")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostJson("/api/account-group", new { name = "x", nature = NatureType.Expense })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync($"/api/account-group/{id}", new { name = "x" }, Json.Options)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostJson($"/api/account-group/{id}/merge", new { targetGroupId = id })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.DeleteAsync($"/api/account-group/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync($"/api/account/{id}", new { name = "x", groupId = id }, Json.Options)).StatusCode);
    }
}
