using Microsoft.AspNetCore.Mvc.Testing;
using api.Infrastructure;
using System.Net;
using System.Security.Claims;
using api.DTOs;
using api.Mcp;
using api.Models.Enums;
using api.Services;
using api.Tests.Integration.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace api.Tests.Integration.Accounting;

// Small helpers to arrange accounts and journal entries through the REST API, shared by the
// accounting, budget and report tests.
public static class AccountingApi
{
    public static async Task<AccountResponseDto> CreateAccountAsync(this TestUser user, string name, NatureType nature)
    {
        var response = await user.Client.PostJson("/api/account", new { name, nature });
        return await response.ReadData<AccountResponseDto>();
    }

    public static async Task<AccountGroupResponseDto> CreateGroupAsync(this TestUser user, string name, NatureType nature)
    {
        var response = await user.Client.PostJson("/api/account-group", new { name, nature });
        return await response.ReadData<AccountGroupResponseDto>();
    }

    public static async Task<AccountResponseDto> CreateAccountAsync(this TestUser user, string name, NatureType nature, Guid groupId)
    {
        var response = await user.Client.PostJson("/api/account", new { name, nature, groupId });
        return await response.ReadData<AccountResponseDto>();
    }

    public static async Task<List<AccountGroupResponseDto>> GetGroupsAsync(this TestUser user)
    {
        var response = await user.Client.GetAsync("/api/account-group");
        return (await response.ReadData<GetAccountGroupsResponseDto>()).Groups.ToList();
    }

    public static async Task<List<AccountResponseDto>> GetAccountsAsync(this TestUser user)
    {
        var response = await user.Client.GetAsync("/api/account");
        return (await response.ReadData<GetAccountsResponseDto>()).Accounts.ToList();
    }

    public static async Task<decimal> BalanceOfAsync(this TestUser user, Guid accountId) =>
        (await user.GetAccountsAsync()).Single(a => a.Id == accountId).Balance;

    public static object Dr(Guid accountId, decimal amount) => new { accountId, type = EntryLineType.Debit, amount };
    public static object Cr(Guid accountId, decimal amount) => new { accountId, type = EntryLineType.Credit, amount };

    public static object Entry(DateTimeOffset date, params object[] lines) =>
        new { title = "Asiento de prueba", date, entryLines = lines };

    public static object Entry(string title, DateTimeOffset date, params object[] lines) =>
        new { title, date, entryLines = lines };

    public static Task<HttpResponseMessage> PostEntryAsync(this TestUser user, object entry) =>
        user.Client.PostJson("/api/entry", entry);

    public static async Task<EntryResponseDto> CreateEntryAsync(this TestUser user, DateTimeOffset date, params object[] lines)
    {
        var response = await user.PostEntryAsync(Entry(date, lines));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadData<EntryResponseDto>();
    }

    // A typical chart: cash, a credit card, salary income and two expense categories.
    public static async Task<Chart> CreateChartAsync(this TestUser user) => new(
        await user.CreateAccountAsync("Caja", NatureType.Asset),
        await user.CreateAccountAsync("Tarjeta", NatureType.Liability),
        await user.CreateAccountAsync("Capital", NatureType.Equity),
        await user.CreateAccountAsync("Sueldo", NatureType.Income),
        await user.CreateAccountAsync("Supermercado", NatureType.Expense),
        await user.CreateAccountAsync("Transporte", NatureType.Expense));

    public static DateTimeOffset Utc(int year, int month, int day) => new(year, month, day, 12, 0, 0, TimeSpan.Zero);

    // The month close-month closes: the calendar month before the current one in Argentina,
    // like the API, so these don't break between 21:00 and midnight on a month's last day.
    public static DateTimeOffset InPreviousMonth(int day = 10) =>
        FirstOfCurrentMonth().AddMonths(-1).AddDays(day - 1);

    public static DateTimeOffset InCurrentMonth() => FirstOfCurrentMonth();

    private static DateTimeOffset FirstOfCurrentMonth()
    {
        var (year, month) = ArgentinaTime.CurrentPeriod(TimeProvider.System);
        return new(year, month, 1, 12, 0, 0, TimeSpan.Zero);
    }
}

public sealed record Chart(
    AccountResponseDto Cash,
    AccountResponseDto Card,
    AccountResponseDto Capital,
    AccountResponseDto Salary,
    AccountResponseDto Groceries,
    AccountResponseDto Transport);

// The MCP tools called directly, as the given user, with services from the running API.
public sealed class McpSession : IDisposable
{
    private readonly IServiceScope _scope;

    // `clock` pins "today" for the tools' defaults; the real clock if left out.
    public McpSession(WebApplicationFactory<Program> factory, Guid userId, TimeProvider? clock = null)
    {
        _scope = factory.Services.CreateScope();
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, userId.ToString())], "test"));
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = principal } };
        var sp = _scope.ServiceProvider;
        Entries = new EntryTools(sp.GetRequiredService<IEntryService>(), sp.GetRequiredService<IAccountService>(), accessor);
        Groups = new AccountGroupTools(sp.GetRequiredService<IAccountService>(), accessor);
        Budgets = new BudgetTools(sp.GetRequiredService<IBudgetService>(), accessor, clock ?? TimeProvider.System);
        Reports = new ReportTools(sp.GetRequiredService<IReportService>(), accessor, clock ?? TimeProvider.System);
    }

    public EntryTools Entries { get; }
    public AccountGroupTools Groups { get; }

    // Creates a rubro with a unique name through MCP and returns its id.
    public async Task<Guid> NewGroupIdAsync(NatureType nature) =>
        Assert.IsType<AccountGroupResponseDto>(await Groups.CreateAccountGroup($"Rubro {Guid.NewGuid():N}", nature)).Id;
    public BudgetTools Budgets { get; }
    public ReportTools Reports { get; }

    public static EntryLineInput Debit(Guid accountId, decimal amount) => new() { AccountId = accountId, Type = EntryLineType.Debit, Amount = amount };
    public static EntryLineInput Credit(Guid accountId, decimal amount) => new() { AccountId = accountId, Type = EntryLineType.Credit, Amount = amount };

    public void Dispose() => _scope.Dispose();
}
