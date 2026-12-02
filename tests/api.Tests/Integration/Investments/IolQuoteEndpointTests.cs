using System.Net;
using System.Net.Http.Headers;
using api.DTOs;
using api.Models;
using api.Tests.Integration.Infrastructure;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using static api.Tests.Integration.Investments.InvestmentApi;

namespace api.Tests.Integration.Investments;

// POST /api/investments/quotes/iol through the whole pipeline, with the HTTP clients
// swapped for stubs: how each outcome maps to a status code and what the body carries.
[Collection(ApiCollection.Name)]
public class IolQuoteEndpointTests(ApiFactory api)
{
    private const string Password = "Endpoint-Secret-Pass-91c2";

    private sealed record Host(HttpClient Client, StubHandler Iol, IAsyncDisposable Factory);

    private static Host CreateHost(ApiFactory api, TestUser user, Func<HttpRequestMessage, HttpResponseMessage> iol)
    {
        var iolHandler = new StubHandler((request, _) => iol(request));
        var dollarHandler = new StubHandler((_, _) => StubHandler.Json("""{"venta": 1500}"""));
        var factory = api.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
            services.AddSingleton<IHttpClientFactory>(new FakeHttpClientFactory(iolHandler, dollarHandler))));
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", user.AccessToken);
        return new Host(client, iolHandler, factory);
    }

    private static HttpResponseMessage Token() => StubHandler.Json("""{"access_token": "tok"}""");

    [Fact]
    public async Task FetchIolQuotes_Valid_Returns200WithoutTheCredentials()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, ticker: "GGAL");
        var host = CreateHost(api, user, r => r.RequestUri!.AbsolutePath == "/token"
            ? Token()
            : StubHandler.Json("""{"ultimoPrecio": 4321, "moneda": "peso_Argentino"}"""));
        await using var _ = host.Factory;

        var response = await host.Client.PostJson($"{Base}/quotes/iol", new { username = "someone", password = Password });

        var raw = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(Password, raw);
        var result = await response.ReadData<QuotesResultDto>();
        Assert.Equal(4321m, Assert.Single(result.Updated).PriceArs);
        Assert.Equal(1500m, result.UsdRate);
    }

    [Fact]
    public async Task FetchIolQuotes_LoginRejected_Returns400WithoutThePassword()
    {
        var user = await api.CreateUserAsync();
        await user.CreateGroupAndHoldingAsync();
        var host = CreateHost(api, user, _ => StubHandler.Status(HttpStatusCode.Unauthorized));
        await using var _ = host.Factory;

        var response = await host.Client.PostJson($"{Base}/quotes/iol", new { username = "someone", password = Password });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain(Password, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task FetchIolQuotes_LockedOut_Returns429WithoutCallingIol()
    {
        var user = await api.CreateUserAsync();
        await user.CreateGroupAndHoldingAsync();
        await using (var db = api.CreateDbContext())
        {
            for (var i = 0; i < 5; i++)
                db.IolLoginFailures.Add(new IolLoginFailure { Id = Guid.NewGuid(), UserId = user.Id, CreatedAt = DateTime.UtcNow.AddMinutes(-i) });
            await db.SaveChangesAsync();
        }
        var host = CreateHost(api, user, _ => Token());
        await using var _ = host.Factory;

        var response = await host.Client.PostJson($"{Base}/quotes/iol", new { username = "someone", password = Password });

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Empty(host.Iol.Requests);
        var body = await response.ReadApi<QuotesResultDto>();
        Assert.False(body.Success);
        Assert.Contains("minuto", body.Message);
    }

    [Fact]
    public async Task FetchIolQuotes_MissingPassword_Returns400WithoutCallingIol()
    {
        var user = await api.CreateUserAsync();
        await user.CreateGroupAndHoldingAsync();
        var host = CreateHost(api, user, _ => Token());
        await using var _ = host.Factory;

        var response = await host.Client.PostJson($"{Base}/quotes/iol", new { username = "someone" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(host.Iol.Requests);
    }

    [Fact]
    public async Task FetchIolQuotes_WithoutToken_Returns401()
    {
        var response = await api.CreateClient().PostJson($"{Base}/quotes/iol", new { username = "a", password = "b" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
