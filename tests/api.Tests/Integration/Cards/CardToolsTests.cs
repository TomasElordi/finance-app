using api.DTOs;
using api.Mcp;
using api.Models.Enums;
using api.Services;
using api.Tests.Integration.Infrastructure;
using static api.Tests.Integration.Cards.CardApi;

namespace api.Tests.Integration.Cards;

[Collection(ApiCollection.Name)]
public class CardToolsTests(ApiFactory api)
{
    private CardTools Tools(McpToolScope scope) => new(scope.Service<ICardService>(), scope.Accessor, TimeProvider.System);

    [Fact]
    public async Task CreateCardItem_Installments_AppearsOnStatementForTheCaller()
    {
        var user = await api.CreateUserAsync();
        using var scope = new McpToolScope(api, user.Id);

        var result = await Tools(scope).CreateCardItem(2026, 3, "TV", 250m, installments: 6, currentInstallment: 2);

        var item = Assert.IsType<CardItemResponseDto>(result);
        Assert.Equal((2026, 2), (item.StartYear, item.StartMonth));
        Assert.Equal(item.Id, Assert.Single((await user.Statement(2026, 7)).Items).Id);
    }

    [Fact]
    public async Task CreateCardItem_InvalidAmount_ReturnsValidationText()
    {
        var user = await api.CreateUserAsync();
        using var scope = new McpToolScope(api, user.Id);

        var result = await Tools(scope).CreateCardItem(2026, 3, "X", 0m);

        Assert.StartsWith("Validation error", Assert.IsType<string>(result));
    }

    [Fact]
    public async Task GetCardStatement_OnlySeesCallersItems()
    {
        var alice = await api.CreateUserAsync();
        var bob = await api.CreateUserAsync();
        await alice.CreateItem(Item(amount: 77m));
        using var scope = new McpToolScope(api, bob.Id);

        var statement = Assert.IsType<CardStatementDto>(await Tools(scope).GetCardStatement(2026, 3));

        Assert.Empty(statement.Items);
    }

    [Fact]
    public async Task UpdateAndDeleteCardItem_OtherUsersItem_AreRejected()
    {
        var alice = await api.CreateUserAsync();
        var bob = await api.CreateUserAsync();
        var item = await alice.CreateItem(Item(amount: 77m));
        using var scope = new McpToolScope(api, bob.Id);
        var tools = Tools(scope);

        var update = await tools.UpdateCardItem(item.Id, 2026, 3, "Hacked", 1m, CardItemType.Expense);
        var delete = await tools.DeleteCardItem(item.Id);

        Assert.StartsWith("Not found", Assert.IsType<string>(update));
        Assert.StartsWith("Not found", Assert.IsType<string>(delete));
        Assert.Equal(77m, Assert.Single((await alice.Statement(2026, 3)).Items).Amount);
    }

    [Fact]
    public async Task CardPeopleTools_AreScopedToCaller()
    {
        var alice = await api.CreateUserAsync();
        var bob = await api.CreateUserAsync();
        var ana = await alice.CreatePerson("Ana");
        using var scope = new McpToolScope(api, bob.Id);
        var tools = Tools(scope);

        Assert.Empty(await tools.ListCardPeople());
        Assert.StartsWith("Not found", Assert.IsType<string>(await tools.DeleteCardPerson(ana.Id)));
        Assert.IsType<PersonDto>(await tools.CreateCardPerson("Ana"));
        Assert.StartsWith("Conflict", Assert.IsType<string>(await tools.CreateCardPerson("ana")));
    }

    [Fact]
    public async Task GetCardUpcoming_ReturnsRemainingInstallments()
    {
        var user = await api.CreateUserAsync();
        await user.CreateItem(Item(amount: 10m, year: 2026, month: 1, installments: 3));
        using var scope = new McpToolScope(api, user.Id);

        var upcoming = Assert.IsType<CardUpcomingDto>(await Tools(scope).GetCardUpcoming(2026, 1));

        Assert.Equal(20m, upcoming.Total);
    }
}
