using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using api.Data;
using api.DTOs;
using api.Exceptions;
using api.Mcp;
using api.Models;
using api.Models.Enums;
using api.Services;
using api.Tests.Integration.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static api.Tests.Integration.Investments.InvestmentApi;

namespace api.Tests.Integration.Investments;

// "Recalcular con dólar MEP": moves a CCL portfolio's history to the MEP of each date, against
// a stand-in for argentinadatos.com. Nothing here talks to the outside world.
[Collection(ApiCollection.Name)]
public class RebaseMepTests(ApiFactory api)
{
    private static readonly DateOnly Initial = new(2026, 3, 2);   // Monday: MEP 1250, CCL 1350
    private static readonly DateOnly Sunday = new(2026, 3, 8);    // no quote: Friday's MEP (1250)
    private static readonly DateOnly Snapshot = new(2026, 3, 9);  // MEP 1250 (from the 2nd)
    private static readonly DateOnly Tuesday = new(2026, 3, 10);  // MEP 1300
    private const decimal LatestMep = 1400;

    private const string MepJson = """
        [
          {"casa": "bolsa", "compra": 1390, "venta": 1400, "fecha": "2026-12-01"},
          {"casa": "bolsa", "compra": 1240, "venta": 1250, "fecha": "2026-03-02"},
          {"casa": "bolsa", "compra": 1290, "venta": 1300, "fecha": "2026-03-10"}
        ]
        """;
    private const string CclJson = """[{"casa": "contadoconliqui", "compra": 1340, "venta": 1350, "fecha": "2026-03-02"}]""";

    private static StubHandler History(Func<HttpResponseMessage>? mep = null) => new((request, _) =>
        request.RequestUri!.AbsolutePath switch
        {
            "/v1/cotizaciones/dolares/bolsa" => mep?.Invoke() ?? StubHandler.Json(MepJson),
            "/v1/cotizaciones/dolares/contadoconliqui" => StubHandler.Json(CclJson),
            _ => StubHandler.Status(HttpStatusCode.NotFound),
        });

    private static InvestmentRateService Service(AppDbContext db, StubHandler? history,
        CapturingLogger<InvestmentRateService>? logger = null) =>
        new(db, new InvestmentService(db, TimeProvider.System),
            new FakeHttpClientFactory(new StubHandler((_, _) => throw new InvalidOperationException()),
                new StubHandler((_, _) => throw new InvalidOperationException()), history),
            TimeProvider.System, logger ?? new CapturingLogger<InvestmentRateService>());

    private sealed record Arranged(TestUser User, Guid HoldingId, Guid ArsIncomeId, Guid UsdIncomeId, Guid SnapshotId);

    // A portfolio as the app left it while it used the CCL (1000 on every date): an initial
    // position, two buys (one with a fee), an income in pesos, one in dollars and an old snapshot.
    private async Task<Arranged> ArrangeCclPortfolioAsync()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync(usdRate: 1000, priceArs: 30000);
        await user.TradeAsync(holding.Id, "Buy", 10, 25000, usdRate: 1000, feeArs: 500, date: Sunday);
        await user.TradeAsync(holding.Id, "Buy", 10, 26000, usdRate: 1000, date: Tuesday);
        Assert.Equal(HttpStatusCode.OK, (await user.PostIncomeAsync(holding.Id, 13000, "ARS", 1000, date: Tuesday)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await user.PostIncomeAsync(holding.Id, 5, "USD", date: Tuesday)).StatusCode);

        await using var db = api.CreateDbContext();
        db.InvestmentTrades.Add(new InvestmentTrade
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            HoldingId = holding.Id,
            Date = Initial,
            Type = InvestmentTradeType.Buy,
            Quantity = 5,
            PriceUsd = 10,
            IsInitial = true,
            CreatedAt = DateTime.UtcNow,
        });
        var snapshotId = Guid.NewGuid();
        db.InvestmentSnapshots.Add(new InvestmentSnapshot
        {
            Id = snapshotId,
            UserId = user.Id,
            Date = Snapshot,
            UsdRate = 1000,
            ValueUsd = 500,
            CostUsd = 400,
            RealizedGainUsd = 10,
            IncomeUsd = 20,
            InvestedUsd = 400,
            Groups = [new InvestmentSnapshotGroup { Id = Guid.NewGuid(), SnapshotId = snapshotId, Name = "G", Color = "blue", ValueUsd = 500, CostUsd = 400 }],
        });
        var stored = await db.InvestmentHoldings.SingleAsync(h => h.Id == holding.Id);
        stored.PreviousPriceArs = 29000;
        stored.PreviousUsdRate = 1000;
        stored.PreviousPriceAt = new DateTime(2026, 3, 10, 15, 0, 0, DateTimeKind.Utc);
        var portfolio = await db.InvestmentPortfolios.SingleAsync(p => p.UserId == user.Id);
        portfolio.UsesMepRate = false;
        await db.SaveChangesAsync();

        var incomes = await db.InvestmentIncomes.Where(i => i.UserId == user.Id).ToListAsync();
        return new Arranged(user, holding.Id,
            incomes.Single(i => i.AmountArs != null).Id, incomes.Single(i => i.AmountArs == null).Id, snapshotId);
    }

    private sealed class FixedUser(Guid userId) : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString())], "test")),
        };
    }

    private async Task AssertStillCclAsync(Arranged a)
    {
        await using var db = api.CreateDbContext();
        Assert.False((await db.InvestmentPortfolios.SingleAsync(p => p.UserId == a.User.Id)).UsesMepRate);
        Assert.All(await db.InvestmentTrades.Where(t => t.HoldingId == a.HoldingId && !t.IsInitial).ToListAsync(),
            t => Assert.Equal(1000m, t.UsdRate));
        Assert.Equal(10m, (await db.InvestmentTrades.SingleAsync(t => t.HoldingId == a.HoldingId && t.IsInitial)).PriceUsd);
        Assert.Equal(13m, (await db.InvestmentIncomes.SingleAsync(i => i.Id == a.ArsIncomeId)).AmountUsd);
        Assert.Equal(500m, (await db.InvestmentSnapshots.SingleAsync(s => s.Id == a.SnapshotId)).ValueUsd);
    }

    // ---- What gets recalculated ----

    [Fact]
    public async Task Rebase_CclPortfolio_ConvertsEverythingWithEachDatesMep()
    {
        var a = await ArrangeCclPortfolioAsync();
        await using var db = api.CreateDbContext();

        var result = await Service(db, History()).RebaseToMepAsync(a.User.Id);

        Assert.Equal(2, result.TradesUpdated);
        Assert.Equal(1, result.InitialPositionsUpdated);
        Assert.Equal(1, result.IncomesUpdated);
        Assert.Equal(2, result.SnapshotsUpdated); // the old one and today's
        Assert.Equal(LatestMep, result.UsdRate);
        Assert.True(result.Portfolio.UsesMepRate);
        Assert.Equal(LatestMep, result.Portfolio.UsdRate);

        await using var check = api.CreateDbContext();
        var trades = await check.InvestmentTrades.Where(t => t.HoldingId == a.HoldingId).ToListAsync();
        // Sunday's buy takes the last quote before it (1250): exact, from the pesos.
        var sunday = trades.Single(t => t.Date == Sunday);
        Assert.Equal(1250m, sunday.UsdRate);
        Assert.Equal(20m, sunday.PriceUsd);
        Assert.Equal(0.4m, sunday.FeeUsd);
        var tuesday = trades.Single(t => t.Date == Tuesday);
        Assert.Equal(1300m, tuesday.UsdRate);
        Assert.Equal(20m, tuesday.PriceUsd);
        // The initial position is scaled by CCL/MEP of its date: 10 × 1350 / 1250.
        var initial = trades.Single(t => t.IsInitial);
        Assert.Null(initial.UsdRate);
        Assert.Equal(10.8m, initial.PriceUsd);

        // PPC: (5 × 10.8 + 10 × 20 + 10 × 20) / 25; the 0.4 fee goes apart.
        var holding = await check.InvestmentHoldings.SingleAsync(h => h.Id == a.HoldingId);
        Assert.Equal(25m, holding.Quantity);
        Assert.Equal(18.16m, holding.AverageCostUsd);
        Assert.Equal(454.4m, holding.InvestedUsd);
        Assert.Equal(0.4m, holding.FeesUsd);
        Assert.Equal(1300m, holding.PreviousUsdRate);

        var arsIncome = await check.InvestmentIncomes.SingleAsync(i => i.Id == a.ArsIncomeId);
        Assert.Equal(1300m, arsIncome.UsdRate);
        Assert.Equal(10m, arsIncome.AmountUsd);
        var usdIncome = await check.InvestmentIncomes.SingleAsync(i => i.Id == a.UsdIncomeId);
        Assert.Null(usdIncome.UsdRate);
        Assert.Equal(5m, usdIncome.AmountUsd);

        // Old snapshot: × 1000 / 1250.
        var snapshot = await check.InvestmentSnapshots.Include(s => s.Groups).SingleAsync(s => s.Id == a.SnapshotId);
        Assert.Equal(1250m, snapshot.UsdRate);
        Assert.Equal(400m, snapshot.ValueUsd);
        Assert.Equal(320m, snapshot.CostUsd);
        Assert.Equal(8m, snapshot.RealizedGainUsd);
        Assert.Equal(16m, snapshot.IncomeUsd);
        Assert.Equal(320m, snapshot.InvestedUsd);
        var group = Assert.Single(snapshot.Groups);
        Assert.Equal(400m, group.ValueUsd);
        Assert.Equal(320m, group.CostUsd);
        // Today's snapshot is retaken at today's MEP.
        var today = await check.InvestmentSnapshots.SingleAsync(s => s.UserId == a.User.Id && s.Date == TodayAr);
        Assert.Equal(LatestMep, today.UsdRate);
        Assert.Equal(25m * 30000m / LatestMep, today.ValueUsd, 10);
    }

    [Fact]
    public async Task Rebase_NoInitialPosition_DoesNotAskForTheCcl()
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync(usdRate: 1000);
        await user.TradeAsync(holding.Id, "Buy", 1, 1300, usdRate: 1000, date: Tuesday);
        await using (var arrange = api.CreateDbContext())
        {
            (await arrange.InvestmentPortfolios.SingleAsync(p => p.UserId == user.Id)).UsesMepRate = false;
            await arrange.SaveChangesAsync();
        }
        var history = History();
        await using var db = api.CreateDbContext();

        await Service(db, history).RebaseToMepAsync(user.Id);

        var request = Assert.Single(history.Requests);
        Assert.Equal("/v1/cotizaciones/dolares/bolsa", request.Uri.AbsolutePath);
        Assert.Equal(1m, (await user.GetPortfolioAsync()).Groups.Single().Holdings.Single().AverageCostUsd);
    }

    // ---- Only once ----

    [Fact]
    public async Task Rebase_SecondTime_ThrowsConflictAndChangesNothing()
    {
        var a = await ArrangeCclPortfolioAsync();
        await using (var db = api.CreateDbContext())
            await Service(db, History()).RebaseToMepAsync(a.User.Id);
        var history = History();

        await using var again = api.CreateDbContext();
        await Assert.ThrowsAsync<ConflictException>(() => Service(again, history).RebaseToMepAsync(a.User.Id));

        Assert.Empty(history.Requests);
        await using var check = api.CreateDbContext();
        Assert.Equal(10.8m, (await check.InvestmentTrades.SingleAsync(t => t.HoldingId == a.HoldingId && t.IsInitial)).PriceUsd);
    }

    [Fact]
    public async Task Rebase_NewPortfolio_IsAlreadyMep()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1400);
        Assert.True((await user.GetPortfolioAsync()).UsesMepRate);

        await using var db = api.CreateDbContext();
        await Assert.ThrowsAsync<ConflictException>(() => Service(db, History()).RebaseToMepAsync(user.Id));
    }

    [Fact]
    public async Task Rebase_NoPortfolioYet_ThrowsConflict()
    {
        var user = await api.CreateUserAsync();
        Assert.True((await user.GetPortfolioAsync()).UsesMepRate);

        await using var db = api.CreateDbContext();
        await Assert.ThrowsAsync<ConflictException>(() => Service(db, History()).RebaseToMepAsync(user.Id));
    }

    // ---- Provider failures: a 400, nothing saved ----

    public static TheoryData<string, Func<HttpResponseMessage>> Failures => new()
    {
        { "500", () => StubHandler.Status(HttpStatusCode.InternalServerError) },
        { "not json", () => StubHandler.Json("<html>oops</html>") },
        { "object", () => StubHandler.Json("""{"venta": 1300}""") },
        { "empty", () => StubHandler.Json("[]") },
        { "timeout", () => throw new TaskCanceledException() },
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task Rebase_ProviderFails_ThrowsValidationAndSavesNothing(string _, Func<HttpResponseMessage> mep)
    {
        var a = await ArrangeCclPortfolioAsync();
        var logger = new CapturingLogger<InvestmentRateService>();
        await using var db = api.CreateDbContext();

        var ex = await Assert.ThrowsAsync<ValidationException>(() => Service(db, History(mep), logger).RebaseToMepAsync(a.User.Id));

        Assert.Contains("dólar histórico", ex.Message);
        await AssertStillCclAsync(a);
        Assert.DoesNotContain(a.User.Id.ToString(), logger.All);
    }

    [Fact]
    public async Task Rebase_TradeBeforeTheSeries_ThrowsWithTheDateAndSavesNothing()
    {
        var a = await ArrangeCclPortfolioAsync();
        await a.User.TradeAsync(a.HoldingId, "Buy", 1, 1000, usdRate: 1000, date: new DateOnly(2018, 1, 5));
        await using var db = api.CreateDbContext();

        var ex = await Assert.ThrowsAsync<ValidationException>(() => Service(db, History()).RebaseToMepAsync(a.User.Id));

        Assert.Contains("05/01/2018", ex.Message);
        await AssertStillCclAsync(a);
    }

    // ---- Isolation ----

    [Fact]
    public async Task Rebase_OnlyTouchesTheCallersPortfolio()
    {
        var owner = await ArrangeCclPortfolioAsync();
        var other = await ArrangeCclPortfolioAsync();
        await using var db = api.CreateDbContext();

        await Service(db, History()).RebaseToMepAsync(owner.User.Id);

        await AssertStillCclAsync(other);
    }

    // ---- REST ----

    private sealed record Host(HttpClient Client, StubHandler History, IAsyncDisposable Factory);

    private Host CreateHost(TestUser user)
    {
        var history = History();
        var dead = new StubHandler((_, _) => throw new InvalidOperationException());
        var factory = api.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
            services.AddSingleton<IHttpClientFactory>(new FakeHttpClientFactory(dead, dead, history))));
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", user.AccessToken);
        return new Host(client, history, factory);
    }

    [Fact]
    public async Task RebaseEndpoint_CclPortfolio_Returns200ThenConflict()
    {
        var a = await ArrangeCclPortfolioAsync();
        var host = CreateHost(a.User);
        await using var _ = host.Factory;

        var response = await host.Client.PostAsync($"{Base}/rebase-mep", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.ReadData<RebaseMepResultDto>();
        Assert.Equal(2, result.TradesUpdated);
        Assert.True(result.Portfolio.UsesMepRate);
        Assert.Equal(18.16m, result.Portfolio.Groups.Single().Holdings.Single().AverageCostUsd);

        var again = await host.Client.PostAsync($"{Base}/rebase-mep", null);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task RebaseEndpoint_ProviderDown_Returns400AndSavesNothing()
    {
        // The test API's dollar history points at a closed port.
        var a = await ArrangeCclPortfolioAsync();

        var response = await a.User.Client.PostAsync($"{Base}/rebase-mep", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertStillCclAsync(a);
    }

    [Fact]
    public async Task RebaseEndpoint_WithoutToken_Returns401()
    {
        var response = await api.CreateClient().PostAsync($"{Base}/rebase-mep", null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ---- MCP: same rules ----

    [Fact]
    public async Task RebaseTool_SameOutcomesAsRest()
    {
        var a = await ArrangeCclPortfolioAsync();

        await using (var down = api.CreateDbContext())
        {
            var failed = await new InvestmentRateTools(Service(down, history: null), new FixedUser(a.User.Id)).RebaseInvestmentsToMep();
            Assert.StartsWith("Validation error:", Assert.IsType<string>(failed));
        }
        await AssertStillCclAsync(a);

        await using (var db = api.CreateDbContext())
        {
            var result = await new InvestmentRateTools(Service(db, History()), new FixedUser(a.User.Id)).RebaseInvestmentsToMep();
            Assert.True(Assert.IsType<RebaseMepResultDto>(result).Portfolio.UsesMepRate);
        }

        await using (var again = api.CreateDbContext())
        {
            var conflict = await new InvestmentRateTools(Service(again, History()), new FixedUser(a.User.Id)).RebaseInvestmentsToMep();
            Assert.StartsWith("Conflict:", Assert.IsType<string>(conflict));
        }
    }
}
