using System.Net;
using api.DTOs;
using api.Models.Enums;
using api.Tests.Integration.Accounting;
using api.Tests.Integration.Infrastructure;

namespace api.Tests.Integration.Cashflow;

// Helpers to arrange the cash flow: a cash rubro with two wallets, and the usual accounts.
internal static class CashflowApi
{
    // 9 December 2026, 12:00 in Argentina.
    public static readonly DateTimeOffset Dec9 = new(2026, 12, 9, 15, 0, 0, TimeSpan.Zero);

    public static async Task<CashChart> CreateCashChartAsync(this TestUser user)
    {
        var cashGroup = await user.CreateGroupAsync("Disponibilidades", NatureType.Asset);
        var response = await user.Client.PutJson($"/api/account-group/{cashGroup.Id}/cash", new { isCash = true });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return new CashChart(
            await user.CreateAccountAsync("Mercado Pago", NatureType.Asset, cashGroup.Id),
            await user.CreateAccountAsync("Caja", NatureType.Asset, cashGroup.Id),
            await user.CreateAccountAsync("Plazo fijo", NatureType.Asset),
            await user.CreateAccountAsync("Tarjeta", NatureType.Liability),
            await user.CreateAccountAsync("Capital", NatureType.Equity),
            await user.CreateAccountAsync("Sueldo", NatureType.Income),
            await user.CreateAccountAsync("Supermercado", NatureType.Expense),
            await user.CreateAccountAsync("Luz", NatureType.Expense));
    }

    public static DateTimeOffset Day(int year, int month, int day) => new(year, month, day, 0, 0, 0, TimeSpan.Zero);

    public static async Task<CashflowDto> GetCashflowAsync(this HttpClient client, int year, int month)
    {
        var response = await client.GetAsync($"/api/cashflow?year={year}&month={month}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadData<CashflowDto>();
    }

    public static object Event(Guid accountId, string date, string title = "Aguinaldo", decimal amount = 100m,
        CashflowEventType type = CashflowEventType.Inflow, Guid? counterpartAccountId = null, bool repeats = false) =>
        new { date, title, amount, type, accountId, counterpartAccountId, repeats };

    public static async Task<CashflowEventResponseDto> CreateEventAsync(this TestUser user, object body)
    {
        var response = await user.Client.PostJson("/api/cashflow/events", body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadData<CashflowEventResponseDto>();
    }

    public static object Card(Guid paymentAccountId, string name = "Visa", int closingDay = 25, int dueDay = 20, Guid? liabilityAccountId = null) =>
        new { name, closingDay, dueDay, paymentAccountId, liabilityAccountId };

    public static async Task<CreditCardResponseDto> CreateCardAsync(this TestUser user, object body)
    {
        var response = await user.Client.PostJson("/api/card/cards", body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadData<CreditCardResponseDto>();
    }

    public static async Task SetExpectedDayAsync(this TestUser user, Guid accountId, int? expectedDay)
    {
        var response = await user.Client.PutJson($"/api/account/{accountId}/expected-day", new { expectedDay });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}

internal sealed record CashChart(
    AccountResponseDto MercadoPago,
    AccountResponseDto Cash,
    AccountResponseDto FixedTerm,
    AccountResponseDto Card,
    AccountResponseDto Capital,
    AccountResponseDto Salary,
    AccountResponseDto Groceries,
    AccountResponseDto Power);
