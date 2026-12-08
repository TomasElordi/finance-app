using System.Net;
using api.DTOs;
using api.Models.Enums;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.Accounting.AccountingApi;

namespace api.Tests.Integration.Accounting;

[Collection(ApiCollection.Name)]
public class AccountTests(ApiFactory api)
{
    [Fact]
    public async Task Get_NewUser_ReturnsEmptyList()
    {
        var user = await api.CreateUserAsync();

        var accounts = await user.GetAccountsAsync();

        Assert.Empty(accounts);
    }

    [Theory]
    [InlineData(NatureType.Asset)]
    [InlineData(NatureType.Liability)]
    [InlineData(NatureType.Equity)]
    [InlineData(NatureType.Income)]
    [InlineData(NatureType.Expense)]
    public async Task Post_ValidAccount_CreatesItWithZeroBalance(NatureType nature)
    {
        var user = await api.CreateUserAsync();

        var created = await user.CreateAccountAsync("Cuenta", nature);

        Assert.NotEqual(Guid.Empty, created.Id);
        Assert.Equal("Cuenta", created.Name);
        Assert.Equal(nature, created.Nature);
        Assert.Equal(0m, created.Balance);
        var listed = Assert.Single(await user.GetAccountsAsync());
        Assert.Equal(created.Id, listed.Id);
        Assert.Equal(nature, listed.Nature);
    }

    [Fact]
    public async Task Post_NameOf100Chars_IsAccepted()
    {
        var user = await api.CreateUserAsync();

        var created = await user.CreateAccountAsync(new string('a', 100), NatureType.Asset);

        Assert.Equal(100, created.Name.Length);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task Post_EmptyName_Returns400(string? name)
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.PostJson("/api/account", new { name, nature = NatureType.Asset });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await user.GetAccountsAsync());
    }

    [Fact]
    public async Task Post_NameLongerThan100_Returns400()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.PostJson("/api/account", new { name = new string('a', 101), nature = NatureType.Asset });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await user.GetAccountsAsync());
    }

    [Fact]
    public async Task Post_UnknownNature_Returns400()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.PostJson("/api/account", new { name = "Caja", nature = "Cosmic" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Post_MissingNature_Returns400()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.PostJson("/api/account", new { name = "Caja" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Post_ClientSuppliedBalance_IsIgnored()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.PostJson("/api/account", new { name = "Caja", nature = NatureType.Asset, balance = 1000m });
        var created = await response.ReadData<AccountResponseDto>();

        Assert.Equal(0m, created.Balance);
        Assert.Equal(0m, await user.BalanceOfAsync(created.Id));
    }

    [Fact]
    public async Task Post_SameNameDifferentNature_IsAccepted()
    {
        var user = await api.CreateUserAsync();

        await user.CreateAccountAsync("Varios", NatureType.Income);
        await user.CreateAccountAsync("Varios", NatureType.Expense);

        Assert.Equal(2, (await user.GetAccountsAsync()).Count);
    }

    [Fact]
    public async Task Post_DuplicateNameSameNature_Returns409()
    {
        var user = await api.CreateUserAsync();
        await user.CreateAccountAsync("Supermercado", NatureType.Expense);

        var response = await user.Client.PostJson("/api/account", new { name = "supermercado", nature = NatureType.Expense });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Single(await user.GetAccountsAsync());
    }

    [Fact]
    public async Task Post_SameNameAsAnotherUsersAccount_IsAccepted()
    {
        var a = await api.CreateUserAsync();
        var b = await api.CreateUserAsync();
        await a.CreateAccountAsync("Caja", NatureType.Asset);

        var created = await b.CreateAccountAsync("Caja", NatureType.Asset);

        Assert.Equal("Caja", created.Name);
    }

    [Fact]
    public async Task Delete_UnusedAccount_Returns204AndRemovesIt()
    {
        var user = await api.CreateUserAsync();
        var account = await user.CreateAccountAsync("Caja", NatureType.Asset);

        var response = await user.Client.DeleteAsync($"/api/account/{account.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await user.GetAccountsAsync());
    }

    [Fact]
    public async Task Delete_UnknownAccount_Returns404()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.DeleteAsync($"/api/account/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Delete_TwiceSameAccount_SecondReturns404()
    {
        var user = await api.CreateUserAsync();
        var account = await user.CreateAccountAsync("Caja", NatureType.Asset);
        await user.Client.DeleteAsync($"/api/account/{account.Id}");

        var response = await user.Client.DeleteAsync($"/api/account/{account.Id}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Delete_MalformedId_Returns4xx()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.DeleteAsync("/api/account/not-a-guid");

        Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest,
            $"Got {(int)response.StatusCode}");
    }

    [Fact]
    public async Task Delete_AccountWithEntries_Returns409AndKeepsIt()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(Utc(2026, 3, 5), Dr(chart.Groceries.Id, 100), Cr(chart.Cash.Id, 100));

        var response = await user.Client.DeleteAsync($"/api/account/{chart.Cash.Id}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.ReadApi<object>();
        Assert.False(body.Success);
        Assert.Contains(await user.GetAccountsAsync(), a => a.Id == chart.Cash.Id);
    }

    [Fact]
    public async Task Delete_AccountWhoseEntriesWereDeleted_Returns204()
    {
        var user = await api.CreateUserAsync();
        var chart = await user.CreateChartAsync();
        var entry = await user.CreateEntryAsync(Utc(2026, 3, 5), Dr(chart.Groceries.Id, 100), Cr(chart.Cash.Id, 100));
        await user.Client.DeleteAsync($"/api/entry/{entry.Id}");

        var response = await user.Client.DeleteAsync($"/api/account/{chart.Cash.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Delete_AccountWithBudgets_Returns409AndKeepsBoth()
    {
        var user = await api.CreateUserAsync();
        var account = await user.CreateAccountAsync("Supermercado", NatureType.Expense);
        var upsert = await user.Client.PostJson("/api/budget/bulk",
            new[] { new { accountId = account.Id, year = 2026, month = 3, amount = 500m } });
        Assert.Equal(HttpStatusCode.OK, upsert.StatusCode);

        var response = await user.Client.DeleteAsync($"/api/account/{account.Id}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Single(await user.GetAccountsAsync());
        var budgets = await (await user.Client.GetAsync("/api/budget?year=2026&month=3")).ReadData<List<BudgetResponseDto>>();
        Assert.Equal(500m, Assert.Single(budgets).Amount);
    }

    [Fact]
    public async Task Delete_AccountAfterRemovingItsBudget_Returns204()
    {
        var user = await api.CreateUserAsync();
        var account = await user.CreateAccountAsync("Supermercado", NatureType.Expense);
        var budget = Assert.Single(await (await user.Client.PostJson("/api/budget/bulk",
            new[] { new { accountId = account.Id, year = 2026, month = 3, amount = 500m } })).ReadData<List<BudgetResponseDto>>());
        Assert.Equal(HttpStatusCode.NoContent, (await user.Client.DeleteAsync($"/api/budget/{budget.Id}")).StatusCode);

        var response = await user.Client.DeleteAsync($"/api/account/{account.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Endpoints_WithoutToken_Return401()
    {
        var anonymous = api.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/account")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.PostJson("/api/account", new { name = "Caja", nature = NatureType.Asset })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.DeleteAsync($"/api/account/{Guid.NewGuid()}")).StatusCode);
    }
}
