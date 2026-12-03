using System.Net;
using api.DTOs;
using api.Mcp;
using api.Services;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace api.Tests.Integration.Cards;

// Creating the same person twice at once used to pass the "already exists" check in both
// requests. The unique index on (user_id, lower(name)) now decides.
[Collection(ApiCollection.Name)]
public class ConcurrentPeopleTests(ApiFactory api)
{
    private const int Rounds = 5;

    [Theory]
    [InlineData(2)]
    [InlineData(8)]
    public async Task CreatePerson_SameNameInParallel_CreatesOnlyOne(int concurrency)
    {
        for (var round = 0; round < Rounds; round++)
        {
            var user = await api.CreateUserAsync();

            // Different case on purpose: the names clash ignoring case.
            var responses = await Task.WhenAll(Enumerable.Range(0, concurrency).Select(i =>
                user.Client.PostJson("/api/card/people", new { Name = i % 2 == 0 ? "Ana" : "ANA" })));

            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
            foreach (var rejected in responses.Where(r => r.StatusCode != HttpStatusCode.OK))
            {
                Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
                Assert.Equal("Ya existe una persona con ese nombre.", (await rejected.ReadApi<PersonDto>()).Message);
            }
            await using var db = api.CreateDbContext();
            Assert.Equal(1, await db.People.CountAsync(p => p.UserId == user.Id));
        }
    }

    [Fact]
    public async Task CreatePerson_SameNameInParallelFromRestAndMcp_CreatesOnlyOne()
    {
        for (var round = 0; round < Rounds; round++)
        {
            var user = await api.CreateUserAsync();

            async Task<object> ViaMcp()
            {
                using var scope = new McpToolScope(api, user.Id);
                return await new CardTools(scope.Service<ICardService>(), scope.Accessor, TimeProvider.System)
                    .CreateCardPerson("Ana");
            }

            var rest = Enumerable.Range(0, 3).Select(_ => user.Client.PostJson("/api/card/people", new { Name = "ana" }));
            var mcp = Enumerable.Range(0, 3).Select(_ => ViaMcp());
            var restTask = Task.WhenAll(rest);
            var mcpTask = Task.WhenAll(mcp);
            await Task.WhenAll(restTask, mcpTask);

            Assert.All(restTask.Result, r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }));
            Assert.All(mcpTask.Result, r => Assert.True(r is PersonDto || r is "Conflict: Ya existe una persona con ese nombre.", $"Unexpected MCP result: {r}"));
            var created = restTask.Result.Count(r => r.StatusCode == HttpStatusCode.OK) + mcpTask.Result.Count(r => r is PersonDto);
            Assert.Equal(1, created);
            await using var db = api.CreateDbContext();
            Assert.Equal(1, await db.People.CountAsync(p => p.UserId == user.Id));
        }
    }

    [Fact]
    public async Task CreatePerson_SameNameForDifferentUsersInParallel_CreatesOneEach()
    {
        var users = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => api.CreateUserAsync()));

        var responses = await Task.WhenAll(users.Select(u => u.Client.PostJson("/api/card/people", new { Name = "Ana" })));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        await using var db = api.CreateDbContext();
        foreach (var user in users)
            Assert.Equal(1, await db.People.CountAsync(p => p.UserId == user.Id));
    }
}
