using System.Net;
using api.DTOs;
using api.Infrastructure;
using api.Models.Enums;
using api.Tests.Integration.Cards;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.Accounting.AccountingApi;

namespace api.Tests.Integration.Accounting;

// Archiving accounts: an account with a zero balance and no running card purchase can be
// frozen and hidden from the selectors without losing its entries. The same rules through
// REST and MCP.
[Collection(ApiCollection.Name)]
public class ArchiveAccountTests(ApiFactory api)
{
    private static Task<HttpResponseMessage> ArchiveAsync(TestUser user, Guid accountId) =>
        user.Client.PostAsync($"/api/account/{accountId}/archive", null);

    private static Task<HttpResponseMessage> UnarchiveAsync(TestUser user, Guid accountId) =>
        user.Client.PostAsync($"/api/account/{accountId}/unarchive", null);

    private static async Task<AccountResponseDto> ArchivedAccountAsync(TestUser user, AccountResponseDto account)
    {
        var response = await ArchiveAsync(user, account.Id);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadData<AccountResponseDto>();
    }

    private static async Task<bool> IsArchivedAsync(TestUser user, Guid accountId) =>
        (await user.GetAccountsAsync()).Single(a => a.Id == accountId).Archived;

    private static async Task<List<EntryResponseDto>> EntriesAsync(TestUser user) =>
        (await (await user.Client.GetAsync("/api/entry?page=1&pageSize=100")).ReadData<GetEntriesResponseDto>()).Entries.ToList();

    // An entry that moves 100 into `account` and one that moves it back out, so the account
    // has entries but a zero balance.
    private static async Task<(EntryResponseDto In, EntryResponseDto Out)> InAndOutAsync(TestUser user, Guid account, Guid other)
    {
        var moveIn = await user.CreateEntryAsync(InCurrentMonth(), Dr(account, 100), Cr(other, 100));
        var moveOut = await user.CreateEntryAsync(InCurrentMonth(), Dr(other, 100), Cr(account, 100));
        return (moveIn, moveOut);
    }

    private static (int Year, int Month) CurrentPeriod() => ArgentinaTime.CurrentPeriod(TimeProvider.System);

    private static (int Year, int Month) Shift((int Year, int Month) period, int months)
    {
        var index = period.Year * 12 + period.Month - 1 + months;
        return (index / 12, index % 12 + 1);
    }

    // ---- Archiving and unarchiving ----

    [Fact]
    public async Task Archive_ZeroBalance_IsListedAsArchived()
    {
        var user = await api.CreateUserAsync();
        var account = await user.CreateAccountAsync("Caja vieja", NatureType.Asset);

        var archived = await ArchivedAccountAsync(user, account);

        Assert.True(archived.Archived);
        Assert.True(await IsArchivedAsync(user, account.Id));
    }

    [Fact]
    public async Task NewAccount_IsNotArchived()
    {
        var user = await api.CreateUserAsync();

        var account = await user.CreateAccountAsync("Caja", NatureType.Asset);

        Assert.False(account.Archived);
        Assert.False(await IsArchivedAsync(user, account.Id));
    }

    [Fact]
    public async Task Archive_WithEntriesThatNetToZero_KeepsThem()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await InAndOutAsync(user, chart.Cash.Id, chart.Capital.Id);

        await ArchivedAccountAsync(user, chart.Cash);

        Assert.Equal(2, (await EntriesAsync(user)).Count);
    }

    [Fact]
    public async Task Unarchive_RestoresAccount()
    {
        var user = await api.CreateUserAsync();
        var account = await ArchivedAccountAsync(user, await user.CreateAccountAsync("Caja vieja", NatureType.Asset));

        var response = await UnarchiveAsync(user, account.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False((await response.ReadData<AccountResponseDto>()).Archived);
        Assert.False(await IsArchivedAsync(user, account.Id));
    }

    [Fact]
    public async Task ArchiveAndUnarchive_AreIdempotent()
    {
        var user = await api.CreateUserAsync();
        var account = await ArchivedAccountAsync(user, await user.CreateAccountAsync("Caja vieja", NatureType.Asset));

        Assert.Equal(HttpStatusCode.OK, (await ArchiveAsync(user, account.Id)).StatusCode);
        Assert.True(await IsArchivedAsync(user, account.Id));
        Assert.Equal(HttpStatusCode.OK, (await UnarchiveAsync(user, account.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await UnarchiveAsync(user, account.Id)).StatusCode);
        Assert.False(await IsArchivedAsync(user, account.Id));
    }

    [Fact]
    public async Task ArchivedAccount_CanBeRenamedAndMoved()
    {
        var user = await api.CreateUserAsync();
        var account = await ArchivedAccountAsync(user, await user.CreateAccountAsync("Caja vieja", NatureType.Asset));
        var other = await user.CreateGroupAsync("Bancos", NatureType.Asset);

        Assert.Equal(HttpStatusCode.OK, (await user.Client.PutJson($"/api/account/{account.Id}", new { name = "Caja 2020", groupId = account.GroupId })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await user.Client.PutJson($"/api/account/{account.Id}", new { name = "Caja 2020", groupId = other.Id })).StatusCode);

        var updated = (await user.GetAccountsAsync()).Single(a => a.Id == account.Id);
        Assert.Equal("Caja 2020", updated.Name);
        Assert.Equal(other.Id, updated.GroupId);
        Assert.True(updated.Archived);
    }

    [Fact]
    public async Task ArchiveAndUnarchive_AccountOfAnotherUser_Return404()
    {
        var owner = await api.CreateUserAsync();
        var other = await api.CreateUserAsync();
        var active = await owner.CreateAccountAsync("Caja", NatureType.Asset);
        var archived = await ArchivedAccountAsync(owner, await owner.CreateAccountAsync("Caja vieja", NatureType.Asset));

        Assert.Equal(HttpStatusCode.NotFound, (await ArchiveAsync(other, active.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await UnarchiveAsync(other, archived.Id)).StatusCode);

        Assert.False(await IsArchivedAsync(owner, active.Id));
        Assert.True(await IsArchivedAsync(owner, archived.Id));
    }

    [Fact]
    public async Task Archive_UnknownAccount_Returns404()
    {
        var user = await api.CreateUserAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await ArchiveAsync(user, Guid.NewGuid())).StatusCode);
    }

    [Fact]
    public async Task Archive_Anonymous_Returns401()
    {
        var anonymous = api.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync($"/api/account/{Guid.NewGuid()}/archive", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync($"/api/account/{Guid.NewGuid()}/unarchive", null)).StatusCode);
    }

    // ---- Conditions: zero balance ----

    [Theory]
    [InlineData(NatureType.Asset)]
    [InlineData(NatureType.Liability)]
    [InlineData(NatureType.Expense)]
    [InlineData(NatureType.Income)]
    public async Task Archive_NonZeroBalance_Returns400(NatureType nature)
    {
        var user = await api.CreateUserAsync();
        var account = await user.CreateAccountAsync("Cuenta", nature);
        var other = await user.CreateAccountAsync("Contrapartida", nature == NatureType.Asset ? NatureType.Equity : NatureType.Asset);
        await user.CreateEntryAsync(InCurrentMonth(), Dr(account.Id, 50), Cr(other.Id, 50));
        Assert.NotEqual(0m, await user.BalanceOfAsync(account.Id));

        var response = await ArchiveAsync(user, account.Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(await IsArchivedAsync(user, account.Id));
    }

    [Fact]
    public async Task Archive_ExpenseAfterClosingTheMonth_IsAllowed()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(InPreviousMonth(), Dr(chart.Groceries.Id, 300), Cr(chart.Cash.Id, 300));
        Assert.Equal(HttpStatusCode.BadRequest, (await ArchiveAsync(user, chart.Groceries.Id)).StatusCode);

        Assert.Equal(HttpStatusCode.Created, (await user.Client.PostAsync("/api/entry/close-month", null)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await ArchiveAsync(user, chart.Groceries.Id)).StatusCode);
    }

    // ---- Conditions: running card purchases ----

    [Fact]
    public async Task Archive_WithPendingInstallments_Returns400NamingThePurchase()
    {
        var user = await api.CreateUserAsync();
        var account = await user.CreateAccountAsync("Electro", NatureType.Expense);
        var (year, month) = Shift(CurrentPeriod(), -2);
        await user.CreateItem(CardApi.Item(name: "Heladera", year: year, month: month, installments: 6, accountId: account.Id));

        var response = await ArchiveAsync(user, account.Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Heladera", await response.Content.ReadAsStringAsync());
        Assert.False(await IsArchivedAsync(user, account.Id));
    }

    [Fact]
    public async Task Archive_WithLastInstallmentThisMonth_Returns400()
    {
        var user = await api.CreateUserAsync();
        var account = await user.CreateAccountAsync("Electro", NatureType.Expense);
        var (year, month) = CurrentPeriod();
        await user.CreateItem(CardApi.Item(year: year, month: month, installments: 3, currentInstallment: 3, accountId: account.Id));

        Assert.Equal(HttpStatusCode.BadRequest, (await ArchiveAsync(user, account.Id)).StatusCode);
    }

    [Fact]
    public async Task Archive_WithPurchaseStartingNextMonth_Returns400()
    {
        var user = await api.CreateUserAsync();
        var account = await user.CreateAccountAsync("Electro", NatureType.Expense);
        var (year, month) = Shift(CurrentPeriod(), 1);
        await user.CreateItem(CardApi.Item(year: year, month: month, accountId: account.Id));

        Assert.Equal(HttpStatusCode.BadRequest, (await ArchiveAsync(user, account.Id)).StatusCode);
    }

    [Fact]
    public async Task Archive_WithRecurringWithoutEnd_Returns400()
    {
        var user = await api.CreateUserAsync();
        var account = await user.CreateAccountAsync("Suscripciones", NatureType.Expense);
        var (year, month) = Shift(CurrentPeriod(), -5);
        await user.CreateItem(CardApi.Item(name: "Streaming", year: year, month: month, isRecurring: true, accountId: account.Id));

        var response = await ArchiveAsync(user, account.Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Streaming", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Archive_WithRecurringEndingNextMonth_Returns400()
    {
        var user = await api.CreateUserAsync();
        var account = await user.CreateAccountAsync("Suscripciones", NatureType.Expense);
        var (year, month) = Shift(CurrentPeriod(), -5);
        var item = await user.CreateItem(CardApi.Item(year: year, month: month, isRecurring: true, accountId: account.Id));
        var (stopYear, stopMonth) = Shift(CurrentPeriod(), 2);
        Assert.Equal(HttpStatusCode.NoContent, (await user.Client.DeleteAsync($"/api/card/items/{item.Id}?fromYear={stopYear}&fromMonth={stopMonth}")).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await ArchiveAsync(user, account.Id)).StatusCode);
    }

    [Fact]
    public async Task Archive_WithFinishedPurchases_IsAllowed()
    {
        var user = await api.CreateUserAsync();
        var account = await user.CreateAccountAsync("Electro", NatureType.Expense);
        var (year, month) = Shift(CurrentPeriod(), -8);
        await user.CreateItem(CardApi.Item(name: "Tele", year: year, month: month, installments: 6, accountId: account.Id));
        var recurring = await user.CreateItem(CardApi.Item(name: "Streaming", year: year, month: month, isRecurring: true, accountId: account.Id));
        var (stopYear, stopMonth) = Shift(CurrentPeriod(), -1);
        Assert.Equal(HttpStatusCode.NoContent, (await user.Client.DeleteAsync($"/api/card/items/{recurring.Id}?fromYear={stopYear}&fromMonth={stopMonth}")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await ArchiveAsync(user, account.Id)).StatusCode);

        // The finished purchases still show in their months.
        var statement = await user.Statement(year, month);
        Assert.Equal(2, statement.Items.Count(i => i.AccountId == account.Id));
    }

    [Fact]
    public async Task Archive_RunningPurchaseOfAnotherAccount_DoesNotBlock()
    {
        var user = await api.CreateUserAsync();
        var account = await user.CreateAccountAsync("Electro", NatureType.Expense);
        var other = await user.CreateAccountAsync("Ropa", NatureType.Expense);
        var (year, month) = CurrentPeriod();
        await user.CreateItem(CardApi.Item(year: year, month: month, installments: 6, accountId: other.Id));
        await user.CreateItem(CardApi.Item(year: year, month: month, installments: 6));

        Assert.Equal(HttpStatusCode.OK, (await ArchiveAsync(user, account.Id)).StatusCode);
    }

    // ---- Entries ----

    [Fact]
    public async Task CreateEntry_WithArchivedAccount_Returns400AndMovesNothing()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await ArchivedAccountAsync(user, chart.Transport);

        var response = await user.PostEntryAsync(Entry(InCurrentMonth(), Dr(chart.Transport.Id, 10), Cr(chart.Cash.Id, 10)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Transporte", await response.Content.ReadAsStringAsync());
        Assert.Empty(await EntriesAsync(user));
        Assert.Equal(0m, await user.BalanceOfAsync(chart.Transport.Id));
        Assert.Equal(0m, await user.BalanceOfAsync(chart.Cash.Id));
    }

    [Fact]
    public async Task BulkEntries_WithArchivedAccount_Returns400AndSavesNone()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await ArchivedAccountAsync(user, chart.Transport);

        var response = await user.Client.PostJson("/api/entry/bulk", new[]
        {
            Entry(InCurrentMonth(), Dr(chart.Groceries.Id, 10), Cr(chart.Cash.Id, 10)),
            Entry(InCurrentMonth(), Dr(chart.Transport.Id, 10), Cr(chart.Cash.Id, 10)),
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await EntriesAsync(user));
    }

    [Fact]
    public async Task UpdateEntry_ToAddArchivedAccount_Returns400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var entry = await user.CreateEntryAsync(InCurrentMonth(), Dr(chart.Groceries.Id, 10), Cr(chart.Cash.Id, 10));
        await ArchivedAccountAsync(user, chart.Transport);

        var response = await user.Client.PutJson($"/api/entry/{entry.Id}", Entry(InCurrentMonth(), Dr(chart.Transport.Id, 10), Cr(chart.Cash.Id, 10)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(10m, await user.BalanceOfAsync(chart.Groceries.Id));
        Assert.Equal(0m, await user.BalanceOfAsync(chart.Transport.Id));
    }

    [Fact]
    public async Task UpdateAndDelete_OldEntryWithArchivedAccount_Return400()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var (moveIn, _) = await InAndOutAsync(user, chart.Cash.Id, chart.Capital.Id);
        await ArchivedAccountAsync(user, chart.Cash);

        var update = await user.Client.PutJson($"/api/entry/{moveIn.Id}", Entry("Otro título", InCurrentMonth(), Dr(chart.Cash.Id, 100), Cr(chart.Capital.Id, 100)));
        var delete = await user.Client.DeleteAsync($"/api/entry/{moveIn.Id}");

        Assert.Equal(HttpStatusCode.BadRequest, update.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, delete.StatusCode);
        Assert.Equal(2, (await EntriesAsync(user)).Count);
        Assert.Equal(0m, await user.BalanceOfAsync(chart.Cash.Id));
    }

    [Fact]
    public async Task Entries_AfterUnarchive_WorkAgain()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var (moveIn, _) = await InAndOutAsync(user, chart.Cash.Id, chart.Capital.Id);
        await ArchivedAccountAsync(user, chart.Cash);

        Assert.Equal(HttpStatusCode.OK, (await UnarchiveAsync(user, chart.Cash.Id)).StatusCode);

        Assert.Equal(HttpStatusCode.Created, (await user.PostEntryAsync(Entry(InCurrentMonth(), Dr(chart.Cash.Id, 5), Cr(chart.Capital.Id, 5)))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await user.Client.PutJson($"/api/entry/{moveIn.Id}", Entry("Otro título", InCurrentMonth(), Dr(chart.Cash.Id, 100), Cr(chart.Capital.Id, 100)))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await user.Client.DeleteAsync($"/api/entry/{moveIn.Id}")).StatusCode);
        Assert.Equal(-95m, await user.BalanceOfAsync(chart.Cash.Id));
    }

    // ---- Card purchases ----

    [Fact]
    public async Task CreateCardItem_WithArchivedAccount_Returns400()
    {
        var user = await api.CreateUserAsync();
        var account = await ArchivedAccountAsync(user, await user.CreateAccountAsync("Electro", NatureType.Expense));

        var response = await user.PostItem(CardApi.Item(accountId: account.Id));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty((await user.Statement(2026, 3)).Items);
    }

    [Fact]
    public async Task UpdateCardItem_ToArchivedAccount_Returns400()
    {
        var user = await api.CreateUserAsync();
        var active = await user.CreateAccountAsync("Ropa", NatureType.Expense);
        var archived = await ArchivedAccountAsync(user, await user.CreateAccountAsync("Electro", NatureType.Expense));
        var item = await user.CreateItem(CardApi.Item(accountId: active.Id));

        var response = await user.Client.PutJson($"/api/card/items/{item.Id}", CardApi.Item(accountId: archived.Id));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(active.Id, Assert.Single((await user.Statement(2026, 3)).Items).AccountId);
    }

    // ---- Rubros ----

    [Fact]
    public async Task ArchiveRubro_AllAccountsArchived_IsAllowed()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync("Movilidad", NatureType.Expense);
        var bus = await user.CreateAccountAsync("Colectivo", NatureType.Expense, group.Id);
        var train = await user.CreateAccountAsync("Tren", NatureType.Expense, group.Id);
        await ArchivedAccountAsync(user, bus);
        await ArchivedAccountAsync(user, train);

        var response = await user.Client.PostAsync($"/api/account-group/{group.Id}/archive", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var archived = await response.ReadData<AccountGroupResponseDto>();
        Assert.True(archived.Archived);
        Assert.Equal(2, archived.AccountCount);
    }

    [Fact]
    public async Task ArchiveRubro_WithOneActiveAccount_Returns400()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync("Movilidad", NatureType.Expense);
        await ArchivedAccountAsync(user, await user.CreateAccountAsync("Colectivo", NatureType.Expense, group.Id));
        await user.CreateAccountAsync("Tren", NatureType.Expense, group.Id);

        var response = await user.Client.PostAsync($"/api/account-group/{group.Id}/archive", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False((await user.GetGroupsAsync()).Single(g => g.Id == group.Id).Archived);
    }

    [Fact]
    public async Task Unarchive_AccountInArchivedRubro_Returns400UntilTheRubroIsUnarchived()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync("Movilidad", NatureType.Expense);
        var bus = await ArchivedAccountAsync(user, await user.CreateAccountAsync("Colectivo", NatureType.Expense, group.Id));
        Assert.Equal(HttpStatusCode.OK, (await user.Client.PostAsync($"/api/account-group/{group.Id}/archive", null)).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await UnarchiveAsync(user, bus.Id)).StatusCode);
        Assert.True(await IsArchivedAsync(user, bus.Id));

        Assert.Equal(HttpStatusCode.OK, (await user.Client.PostAsync($"/api/account-group/{group.Id}/unarchive", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await UnarchiveAsync(user, bus.Id)).StatusCode);
    }

    [Fact]
    public async Task Unarchive_AccountMovedOutOfArchivedRubro_IsAllowed()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync("Movilidad", NatureType.Expense);
        var bus = await ArchivedAccountAsync(user, await user.CreateAccountAsync("Colectivo", NatureType.Expense, group.Id));
        await user.Client.PostAsync($"/api/account-group/{group.Id}/archive", null);
        var other = await user.CreateGroupAsync("Transporte", NatureType.Expense);
        Assert.Equal(HttpStatusCode.OK, (await user.Client.PutJson($"/api/account/{bus.Id}", new { name = "Colectivo", groupId = other.Id })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await UnarchiveAsync(user, bus.Id)).StatusCode);
    }

    // ---- Names ----

    [Fact]
    public async Task CreateAccount_NamedLikeArchivedOne_ReturnsConflictSuggestingUnarchive()
    {
        var user = await api.CreateUserAsync();
        await ArchivedAccountAsync(user, await user.CreateAccountAsync("Caja vieja", NatureType.Asset));

        var response = await user.Client.PostJson("/api/account", new { name = "caja vieja", nature = NatureType.Asset });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("archived", await response.Content.ReadAsStringAsync());
        Assert.Single(await user.GetAccountsAsync());
    }

    // ---- Month closing ----

    [Fact]
    public async Task CloseMonth_WithArchivedAccount_WorksAndLeavesItAlone()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await ArchivedAccountAsync(user, chart.Transport);
        await user.CreateEntryAsync(InPreviousMonth(), Dr(chart.Groceries.Id, 300), Cr(chart.Cash.Id, 300));

        var response = await user.Client.PostAsync("/api/entry/close-month", null);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var closing = await response.ReadData<EntryResponseDto>();
        Assert.DoesNotContain(closing.EntryLines, l => l.AccountId == chart.Transport.Id);
        Assert.Equal(0m, await user.BalanceOfAsync(chart.Transport.Id));
        Assert.True(await IsArchivedAsync(user, chart.Transport.Id));
    }

    // ---- MCP ----

    [Fact]
    public async Task Mcp_ArchiveAndUnarchive_AndListShowsTheFlag()
    {
        var user = await api.CreateUserAsync();
        var account = await user.CreateAccountAsync("Caja vieja", NatureType.Asset);
        using var mcp = new McpSession(api, user.Id);

        var archived = Assert.IsType<AccountResponseDto>(await mcp.Entries.ArchiveAccount(account.Id));
        Assert.True(archived.Archived);
        Assert.True(Assert.Single(await mcp.Entries.ListAccounts()).Archived);

        var restored = Assert.IsType<AccountResponseDto>(await mcp.Entries.ArchiveAccount(account.Id, archived: false));
        Assert.False(restored.Archived);
        Assert.False(Assert.Single(await mcp.Entries.ListAccounts()).Archived);
    }

    [Fact]
    public async Task Mcp_ArchiveWithBalance_IsRejectedLikeRest()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(InCurrentMonth(), Dr(chart.Cash.Id, 50), Cr(chart.Capital.Id, 50));
        using var mcp = new McpSession(api, user.Id);

        var result = await mcp.Entries.ArchiveAccount(chart.Cash.Id);

        Assert.StartsWith("Validation error:", Assert.IsType<string>(result));
        Assert.False(await IsArchivedAsync(user, chart.Cash.Id));
    }

    [Fact]
    public async Task Mcp_ArchiveAccountOfAnotherUser_ReturnsNotFound()
    {
        var owner = await api.CreateUserAsync();
        var other = await api.CreateUserAsync();
        var account = await owner.CreateAccountAsync("Caja", NatureType.Asset);
        using var mcp = new McpSession(api, other.Id);

        var result = await mcp.Entries.ArchiveAccount(account.Id);

        Assert.StartsWith("Not found:", Assert.IsType<string>(result));
        Assert.False(await IsArchivedAsync(owner, account.Id));
    }

    [Fact]
    public async Task Mcp_EntriesOnArchivedAccount_AreRejected()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var (moveIn, _) = await InAndOutAsync(user, chart.Cash.Id, chart.Capital.Id);
        await ArchivedAccountAsync(user, chart.Cash);
        using var mcp = new McpSession(api, user.Id);

        var created = await mcp.Entries.CreateEntry("Café", InCurrentMonth(), [McpSession.Debit(chart.Groceries.Id, 5), McpSession.Credit(chart.Cash.Id, 5)]);
        var deleted = await mcp.Entries.DeleteEntry(moveIn.Id);

        Assert.StartsWith("Validation error:", created);
        Assert.StartsWith("Validation error:", deleted);
        Assert.Equal(2, (await EntriesAsync(user)).Count);
    }
}
