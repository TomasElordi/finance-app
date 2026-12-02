using System.Net;
using api.DTOs;
using api.Models.Enums;
using api.Tests.Integration.Infrastructure;

namespace api.Tests.Integration.Cards;

// Small helpers for the card endpoints. Every request body is built from the defaults
// below and whatever the test overrides.
internal static class CardApi
{
    public static object Item(
        string name = "Compra",
        decimal amount = 100m,
        CardItemType type = CardItemType.Expense,
        int year = 2026,
        int month = 3,
        int installments = 1,
        int currentInstallment = 1,
        bool isRecurring = false,
        bool fromThisMonth = false,
        Guid? personId = null,
        Guid? accountId = null) => new
    {
        Name = name,
        Amount = amount,
        Type = type,
        Year = year,
        Month = month,
        Installments = installments,
        CurrentInstallment = currentInstallment,
        IsRecurring = isRecurring,
        FromThisMonth = fromThisMonth,
        PersonId = personId,
        AccountId = accountId,
    };

    public static Task<HttpResponseMessage> PostItem(this TestUser user, object body) =>
        user.Client.PostJson("/api/card/items", body);

    public static async Task<CardItemResponseDto> CreateItem(this TestUser user, object body)
    {
        var response = await user.PostItem(body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadData<CardItemResponseDto>();
    }

    public static async Task<CardStatementDto> Statement(this TestUser user, int year, int month)
    {
        var response = await user.Client.GetAsync($"/api/card/statement?year={year}&month={month}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadData<CardStatementDto>();
    }

    public static async Task<CardUpcomingDto> Upcoming(this TestUser user, int year, int month)
    {
        var response = await user.Client.GetAsync($"/api/card/upcoming?year={year}&month={month}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadData<CardUpcomingDto>();
    }

    public static async Task<PersonDto> CreatePerson(this TestUser user, string name)
    {
        var response = await user.Client.PostJson("/api/card/people", new { Name = name });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadData<PersonDto>();
    }

    public static async Task<AccountResponseDto> CreateAccount(this TestUser user, string name = "Gastos tarjeta")
    {
        var response = await user.Client.PostJson("/api/account", new { Name = name, Nature = NatureType.Expense });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadData<AccountResponseDto>();
    }
}
