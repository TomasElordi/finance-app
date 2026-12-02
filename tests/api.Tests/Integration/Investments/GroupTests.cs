using System.Net;
using api.DTOs;
using api.Models;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static api.Tests.Integration.Investments.InvestmentApi;

namespace api.Tests.Integration.Investments;

[Collection(ApiCollection.Name)]
public class GroupTests(ApiFactory api)
{
    [Fact]
    public async Task CreateGroup_Valid_ReturnsGroupWithNextSortOrder()
    {
        var user = await api.CreateUserAsync();

        var first = await user.CreateGroupAsync("Oro");
        var response = await user.Client.PostJson($"{Base}/groups", new { name = "  Bonos  ", color = "green", allowFractional = true });

        var second = await response.ReadData<InvestmentGroupDto>();
        Assert.Equal("Bonos", second.Name);
        Assert.Equal("green", second.Color);
        Assert.True(second.AllowFractional);
        Assert.Equal(first.SortOrder + 1, second.SortOrder);
        var portfolio = await user.GetPortfolioAsync();
        Assert.Equal(["Oro", "Bonos"], portfolio.Groups.Select(g => g.Name));
    }

    [Theory]
    [InlineData("", "blue")]
    [InlineData("   ", "blue")]
    [InlineData("Ok", "magenta")]
    [InlineData("Ok", "")]
    [InlineData("Ok", "BLUE")]
    public async Task CreateGroup_InvalidNameOrColor_Returns400(string name, string color)
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.PostJson($"{Base}/groups", new { name, color });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty((await user.GetPortfolioAsync()).Groups);
    }

    [Fact]
    public async Task CreateGroup_NameOver100Chars_Returns400()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.PostJson($"{Base}/groups", new { name = new string('a', 101), color = "blue" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateGroup_Name100Chars_IsAccepted()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.PostJson($"{Base}/groups", new { name = new string('a', 100), color = "blue" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task CreateGroup_MissingFields_Returns400()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.PostJson($"{Base}/groups", new { name = "Oro" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateGroup_DuplicateNameIgnoringCase_Returns409()
    {
        var user = await api.CreateUserAsync();
        await user.CreateGroupAsync("Acciones");

        var response = await user.Client.PostJson($"{Base}/groups", new { name = "ACCIONES", color = "red" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task CreateGroup_SameNameAsAnotherUsersGroup_IsAccepted()
    {
        var owner = await api.CreateUserAsync();
        var other = await api.CreateUserAsync();
        await owner.CreateGroupAsync("Acciones");

        var response = await other.Client.PostJson($"{Base}/groups", new { name = "Acciones", color = "red" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task CreateGroup_At50Groups_Returns400()
    {
        var user = await api.CreateUserAsync();
        await using (var db = api.CreateDbContext())
        {
            for (var i = 0; i < 50; i++)
                db.InvestmentGroups.Add(new InvestmentGroup { Id = Guid.NewGuid(), UserId = user.Id, Name = $"G{i}", Color = "blue", SortOrder = i });
            await db.SaveChangesAsync();
        }

        var response = await user.Client.PostJson($"{Base}/groups", new { name = "One more", color = "blue" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using var check = api.CreateDbContext();
        Assert.Equal(50, await check.InvestmentGroups.CountAsync(g => g.UserId == user.Id));
    }

    [Fact]
    public async Task CreateGroup_At49Groups_IsAccepted()
    {
        var user = await api.CreateUserAsync();
        await using (var db = api.CreateDbContext())
        {
            for (var i = 0; i < 49; i++)
                db.InvestmentGroups.Add(new InvestmentGroup { Id = Guid.NewGuid(), UserId = user.Id, Name = $"G{i}", Color = "blue", SortOrder = i });
            await db.SaveChangesAsync();
        }

        var response = await user.Client.PostJson($"{Base}/groups", new { name = "The 50th", color = "blue" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(49, (await response.ReadData<InvestmentGroupDto>()).SortOrder);
    }

    [Fact]
    public async Task UpdateGroup_Valid_ChangesNameColorAndFractional()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync("Oro");

        var response = await user.Client.PutJson($"{Base}/groups/{group.Id}", new { name = "Gold", color = "amber", allowFractional = true });

        var updated = await response.ReadData<InvestmentGroupDto>();
        Assert.Equal("Gold", updated.Name);
        Assert.Equal("amber", updated.Color);
        Assert.True(updated.AllowFractional);
        Assert.Equal(group.SortOrder, updated.SortOrder);
    }

    [Fact]
    public async Task UpdateGroup_KeepingItsOwnNameWithOtherCase_IsAccepted()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync("Oro");

        var response = await user.Client.PutJson($"{Base}/groups/{group.Id}", new { name = "ORO", color = "blue" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task UpdateGroup_NameOfAnotherGroup_Returns409()
    {
        var user = await api.CreateUserAsync();
        await user.CreateGroupAsync("Oro");
        var bonds = await user.CreateGroupAsync("Bonos");

        var response = await user.Client.PutJson($"{Base}/groups/{bonds.Id}", new { name = "oro", color = "blue" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task UpdateGroup_InvalidColor_Returns400()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();

        var response = await user.Client.PutJson($"{Base}/groups/{group.Id}", new { name = "X", color = "black" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UpdateGroup_Unknown_Returns404()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.PutJson($"{Base}/groups/{Guid.NewGuid()}", new { name = "X", color = "blue" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task DeleteGroup_Empty_Returns204AndRemovesIt()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();

        var response = await user.Client.DeleteAsync($"{Base}/groups/{group.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty((await user.GetPortfolioAsync()).Groups);
    }

    [Fact]
    public async Task DeleteGroup_WithHoldings_Returns409AndKeepsIt()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id);

        var response = await user.Client.DeleteAsync($"{Base}/groups/{group.Id}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Single((await user.GetPortfolioAsync()).Groups.Single().Holdings);
    }

    [Fact]
    public async Task DeleteGroup_AfterMovingItsHoldings_Returns204()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();
        var target = await user.CreateGroupAsync();
        var holding = await user.CreateHoldingAsync(group.Id, ticker: "MOVE");

        var move = await user.Client.PutJson($"{Base}/holdings/{holding.Id}",
            new { groupId = target.Id, ticker = "MOVE", priceArs = holding.PriceArs, targetPercent = holding.TargetPercent });
        Assert.Equal(HttpStatusCode.OK, move.StatusCode);

        var response = await user.Client.DeleteAsync($"{Base}/groups/{group.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task DeleteGroup_Unknown_Returns404()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.DeleteAsync($"{Base}/groups/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task DeleteGroup_InvalidId_Returns4xx()
    {
        var user = await api.CreateUserAsync();

        var response = await user.Client.DeleteAsync($"{Base}/groups/not-a-guid");

        Assert.InRange((int)response.StatusCode, 400, 499);
    }
}
