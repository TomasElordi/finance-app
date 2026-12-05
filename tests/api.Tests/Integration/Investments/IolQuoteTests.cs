using System.Net;
using System.Text.Json;
using api.Data;
using api.DTOs;
using api.Exceptions;
using api.Models;
using api.Services;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static api.Tests.Integration.Investments.InvestmentApi;

namespace api.Tests.Integration.Investments;

// "Traer cotizaciones" against stand-ins for IOL and dolarapi: the real service, the real
// database, fake HTTP underneath. Nothing here talks to the outside world.
[Collection(ApiCollection.Name)]
public class IolQuoteTests(ApiFactory api)
{
    private const string Username = "iol-user@example.test";
    private const string Password = "Pa$$w0rd-NeverLogged-7f3c";
    private const string Token = "iol-access-token";

    // One service with its stubs. Quotes are answered per symbol by `Quotes`: a plain
    // "GGAL" key answers on BYMA, a "nYSE/IEF" key on that market; anything else is a 404.
    private sealed class Iol : IAsyncDisposable
    {
        public required AppDbContext Db { get; init; }
        public required StubHandler IolHandler { get; init; }
        public required StubHandler DollarHandler { get; init; }
        public required CapturingLogger<InvestmentQuoteService> Logger { get; init; }
        public required InvestmentQuoteService Service { get; init; }

        public IEnumerable<SentRequest> TokenRequests => IolHandler.Requests.Where(r => r.Uri.AbsolutePath == "/token");
        public IEnumerable<SentRequest> QuoteRequests => IolHandler.Requests.Where(r => r.Uri.AbsolutePath != "/token");

        public Task<QuotesResultDto> FetchAsync(Guid userId, string username = Username, string password = Password) =>
            Service.FetchFromIolAsync(userId, new IolQuotesRequestDto { Username = username, Password = password });

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    private static HttpResponseMessage Quote(decimal price, string moneda = "peso_Argentino") =>
        StubHandler.Json($$"""{"ultimoPrecio": {{price.ToString(System.Globalization.CultureInfo.InvariantCulture)}}, "moneda": "{{moneda}}"}""");

    private static string SymbolOf(Uri uri) => Uri.UnescapeDataString(uri.Segments[^2].TrimEnd('/'));
    private static string MarketOf(Uri uri) => uri.Segments[3].TrimEnd('/');

    private Iol CreateIol(
        Dictionary<string, Func<HttpResponseMessage>>? quotes = null,
        Func<HttpResponseMessage>? token = null,
        Func<HttpResponseMessage>? dollar = null)
    {
        quotes ??= [];
        var iolHandler = new StubHandler((request, _) =>
        {
            if (request.RequestUri!.AbsolutePath == "/token")
                return token?.Invoke() ?? StubHandler.Json($$"""{"access_token": "{{Token}}", "token_type": "bearer"}""");
            var market = MarketOf(request.RequestUri);
            var symbol = SymbolOf(request.RequestUri);
            return quotes.TryGetValue($"{market}/{symbol}", out var answer) ||
                   (market == "bCBA" && quotes.TryGetValue(symbol, out answer))
                ? answer()
                : StubHandler.Status(HttpStatusCode.NotFound);
        });
        var dollarHandler = new StubHandler((_, _) =>
            dollar?.Invoke() ?? StubHandler.Json("""{"compra": 1180, "venta": 1200, "casa": "contadoconliqui"}"""));
        var db = api.CreateDbContext();
        var logger = new CapturingLogger<InvestmentQuoteService>();
        return new Iol
        {
            Db = db,
            IolHandler = iolHandler,
            DollarHandler = dollarHandler,
            Logger = logger,
            Service = new InvestmentQuoteService(db, new InvestmentService(db, TimeProvider.System),
                new FakeHttpClientFactory(iolHandler, dollarHandler), logger),
        };
    }

    private async Task AddFailuresAsync(Guid userId, params TimeSpan[] ago)
    {
        await using var db = api.CreateDbContext();
        foreach (var a in ago)
            db.IolLoginFailures.Add(new IolLoginFailure { Id = Guid.NewGuid(), UserId = userId, CreatedAt = DateTime.UtcNow - a });
        await db.SaveChangesAsync();
    }

    private async Task<int> FailuresAsync(Guid userId)
    {
        await using var db = api.CreateDbContext();
        return await db.IolLoginFailures.CountAsync(f => f.UserId == userId);
    }

    private static void AssertNoSecrets(Iol iol, object? result = null, Exception? error = null)
    {
        Assert.DoesNotContain(Password, iol.Logger.All);
        Assert.DoesNotContain(Token, iol.Logger.All);
        if (result != null)
            Assert.DoesNotContain(Password, JsonSerializer.Serialize(result, Json.Options));
        if (error != null)
            Assert.DoesNotContain(Password, error.ToString());
    }

    // ---- Happy path ----

    [Fact]
    public async Task FetchFromIol_Valid_UpdatesPricesAndTheCclRate()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();
        var ggal = await user.CreateHoldingAsync(group.Id, ticker: "GGAL", priceArs: 4000);
        var sp500 = await user.CreateHoldingAsync(group.Id, ticker: "SP500", marketSymbol: "SPY", priceArs: 20_000);
        var manual = await user.CreateHoldingAsync(group.Id, ticker: "MANUAL", priceArs: 7, autoPrice: false);
        await using var iol = CreateIol(new()
        {
            ["GGAL"] = () => Quote(5000),
            ["SPY"] = () => Quote(30_000.5m),
        });

        var result = await iol.FetchAsync(user.Id);

        Assert.Equal(1200m, result.UsdRate);
        Assert.Empty(result.NotFound);
        Assert.Equal(["GGAL", "SP500"], result.Updated.Select(q => q.Ticker));
        Assert.Equal("SPY", result.Updated.Single(q => q.Ticker == "SP500").Symbol);
        Assert.Null(result.Updated.Single(q => q.Ticker == "GGAL").QuotedUsd);
        var stored = (await user.GetPortfolioAsync()).Groups.Single().Holdings.ToDictionary(h => h.Id);
        Assert.Equal(5000m, stored[ggal.Id].PriceArs);
        Assert.Equal(4000m, stored[ggal.Id].PreviousPriceArs);
        Assert.Equal(30_000.5m, stored[sp500.Id].PriceArs);
        Assert.Equal(7m, stored[manual.Id].PriceArs);
        Assert.Equal(1200m, (await user.GetPortfolioAsync()).UsdRate);
        Assert.Equal(1200m, result.Portfolio.UsdRate);
        AssertNoSecrets(iol, result);
    }

    [Fact]
    public async Task FetchFromIol_Valid_SendsPasswordGrantAndBearerToken()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, ticker: "GGAL");
        await user.CreateHoldingAsync(group.Id, ticker: "MANUAL", autoPrice: false);
        await using var iol = CreateIol(new() { ["GGAL"] = () => Quote(10) });

        await iol.FetchAsync(user.Id, username: "  " + Username + "  ");

        var tokenRequest = Assert.Single(iol.TokenRequests);
        Assert.Equal(HttpMethod.Post, tokenRequest.Method);
        Assert.Equal(new Uri(FakeHttpClientFactory.IolBase, "token"), tokenRequest.Uri);
        var form = tokenRequest.Body.Split('&').Select(p => p.Split('='))
            .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1].Replace('+', ' ')));
        Assert.Equal("password", form["grant_type"]);
        Assert.Equal(Username, form["username"]);
        Assert.Equal(Password, form["password"]);
        var quote = Assert.Single(iol.QuoteRequests);
        Assert.Equal(HttpMethod.Get, quote.Method);
        Assert.Equal("/api/v2/bCBA/Titulos/GGAL/Cotizacion", quote.Uri.AbsolutePath);
        Assert.Equal($"Bearer {Token}", quote.Authorization);
        Assert.Single(iol.DollarHandler.Requests);
        Assert.Equal("/v1/dolares/contadoconliqui", iol.DollarHandler.Requests.Single().Uri.AbsolutePath);
    }

    // ---- Input checks (nothing is sent to IOL) ----

    [Theory]
    [InlineData("", "secret")]
    [InlineData("   ", "secret")]
    [InlineData("user", "")]
    [InlineData(null, "secret")]
    [InlineData("user", null)]
    public async Task FetchFromIol_MissingCredentials_ThrowsValidationWithoutCallingIol(string? username, string? password)
    {
        var user = await api.CreateUserAsync();
        var (_, _) = await user.CreateGroupAndHoldingAsync();
        await using var iol = CreateIol();

        await Assert.ThrowsAsync<ValidationException>(() => iol.FetchAsync(user.Id, username!, password!));

        Assert.Empty(iol.IolHandler.Requests);
        Assert.Empty(iol.DollarHandler.Requests);
    }

    [Theory]
    [InlineData(201, 10)]
    [InlineData(10, 201)]
    [InlineData(100_000, 10)]
    [InlineData(10, 100_000)]
    public async Task FetchFromIol_CredentialsTooLong_ThrowsValidationWithoutCallingIol(int usernameLength, int passwordLength)
    {
        var user = await api.CreateUserAsync();
        await user.CreateGroupAndHoldingAsync();
        await using var iol = CreateIol();

        await Assert.ThrowsAsync<ValidationException>(() =>
            iol.FetchAsync(user.Id, new string('u', usernameLength), new string('p', passwordLength)));

        Assert.Empty(iol.IolHandler.Requests);
    }

    [Fact]
    public async Task FetchFromIol_Credentials200Chars_AreAccepted()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, ticker: "GGAL");
        await using var iol = CreateIol(new() { ["GGAL"] = () => Quote(10) });

        var result = await iol.FetchAsync(user.Id, new string('u', 200), new string('p', 200));

        Assert.Single(result.Updated);
    }

    [Fact]
    public async Task FetchFromIol_NoHoldingWithAutoPrice_ThrowsValidationWithoutCallingIol()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, autoPrice: false);
        await using var iol = CreateIol();

        await Assert.ThrowsAsync<ValidationException>(() => iol.FetchAsync(user.Id));

        Assert.Empty(iol.IolHandler.Requests);
        Assert.Empty(iol.DollarHandler.Requests);
    }

    [Fact]
    public async Task FetchFromIol_ArchivedHolding_IsNotQuoted()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, ticker: "GGAL", priceArs: 4000);
        var old = await user.CreateHoldingAsync(group.Id, ticker: "OLD", priceArs: 7);
        await user.Client.PostAsync($"{Base}/holdings/{old.Id}/archive", null);
        await using var iol = CreateIol(new() { ["GGAL"] = () => Quote(10), ["OLD"] = () => Quote(99) });

        var result = await iol.FetchAsync(user.Id);

        Assert.Equal("GGAL", Assert.Single(result.Updated).Ticker);
        Assert.Empty(result.NotFound);
        Assert.DoesNotContain(iol.IolHandler.Requests, r => r.Uri.AbsolutePath.Contains("OLD"));
    }

    [Fact]
    public async Task FetchFromIol_NoHoldingsAtAll_ThrowsValidation()
    {
        var user = await api.CreateUserAsync();
        await using var iol = CreateIol();

        await Assert.ThrowsAsync<ValidationException>(() => iol.FetchAsync(user.Id));

        Assert.Empty(iol.IolHandler.Requests);
    }

    // ---- Login ----

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task FetchFromIol_LoginRejected_RecordsAFailureAndStops(HttpStatusCode status)
    {
        var user = await api.CreateUserAsync();
        var (_, holding) = await user.CreateGroupAndHoldingAsync(priceArs: 1000);
        await using var iol = CreateIol(token: () => StubHandler.Json("""{"error":"invalid_grant"}""", status));

        var error = await Assert.ThrowsAsync<ValidationException>(() => iol.FetchAsync(user.Id));

        Assert.Equal(1, await FailuresAsync(user.Id));
        Assert.Empty(iol.QuoteRequests);
        Assert.Equal(1000m, (await user.GetPortfolioAsync()).Groups.Single().Holdings.Single().PriceArs);
        AssertNoSecrets(iol, error: error);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task FetchFromIol_LoginServerError_ThrowsValidationWithoutRecordingAFailure(HttpStatusCode status)
    {
        var user = await api.CreateUserAsync();
        await user.CreateGroupAndHoldingAsync();
        await using var iol = CreateIol(token: () => StubHandler.Status(status));

        var error = await Assert.ThrowsAsync<ValidationException>(() => iol.FetchAsync(user.Id));

        Assert.Equal(0, await FailuresAsync(user.Id));
        Assert.Empty(iol.QuoteRequests);
        AssertNoSecrets(iol, error: error);
    }

    [Fact]
    public async Task FetchFromIol_FiveRecentFailures_ThrowsTooManyAttemptsWithoutCallingIol()
    {
        var user = await api.CreateUserAsync();
        await user.CreateGroupAndHoldingAsync();
        await AddFailuresAsync(user.Id, TimeSpan.FromMinutes(14), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(5),
            TimeSpan.FromMinutes(2), TimeSpan.FromSeconds(10));
        await using var iol = CreateIol();

        var error = await Assert.ThrowsAsync<TooManyAttemptsException>(() => iol.FetchAsync(user.Id));

        Assert.Empty(iol.IolHandler.Requests);
        Assert.Empty(iol.DollarHandler.Requests);
        // The oldest of the five frees up in about a minute.
        Assert.Contains(" 1 minuto.", error.Message);
    }

    [Fact]
    public async Task FetchFromIol_FiveRejectedLoginsInARow_SixthIsBlockedBeforeReachingIol()
    {
        var user = await api.CreateUserAsync();
        await user.CreateGroupAndHoldingAsync();
        await using var iol = CreateIol(token: () => StubHandler.Status(HttpStatusCode.Unauthorized));

        for (var i = 0; i < 5; i++)
            await Assert.ThrowsAsync<ValidationException>(() => iol.FetchAsync(user.Id));
        var error = await Assert.ThrowsAsync<TooManyAttemptsException>(() => iol.FetchAsync(user.Id));

        Assert.Equal(5, iol.TokenRequests.Count());
        Assert.Equal(5, await FailuresAsync(user.Id));
        Assert.Contains("15 minutos", error.Message);
    }

    [Fact]
    public async Task FetchFromIol_FourRecentFailures_StillTriesIol()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, ticker: "GGAL");
        await AddFailuresAsync(user.Id, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(4));
        await using var iol = CreateIol(new() { ["GGAL"] = () => Quote(10) });

        var result = await iol.FetchAsync(user.Id);

        Assert.Single(result.Updated);
    }

    [Fact]
    public async Task FetchFromIol_FailuresOlderThan15Minutes_DoNotCount()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, ticker: "GGAL");
        await AddFailuresAsync(user.Id, TimeSpan.FromMinutes(16), TimeSpan.FromMinutes(20), TimeSpan.FromMinutes(30),
            TimeSpan.FromHours(2), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(4));
        await using var iol = CreateIol(new() { ["GGAL"] = () => Quote(10) });

        var result = await iol.FetchAsync(user.Id);

        Assert.Single(result.Updated);
    }

    [Fact]
    public async Task FetchFromIol_AnotherUsersFailures_DoNotBlock()
    {
        var blocked = await api.CreateUserAsync();
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, ticker: "GGAL");
        await AddFailuresAsync(blocked.Id, Enumerable.Repeat(TimeSpan.FromMinutes(1), 10).ToArray());
        await using var iol = CreateIol(new() { ["GGAL"] = () => Quote(10) });

        var result = await iol.FetchAsync(user.Id);

        Assert.Single(result.Updated);
    }

    [Fact]
    public async Task FetchFromIol_NetworkErrorOnLogin_ThrowsValidationAndLogsOnlyTheErrorType()
    {
        var user = await api.CreateUserAsync();
        await user.CreateGroupAndHoldingAsync();
        // Even if the transport put the request body in its message, it must not be logged.
        await using var iol = CreateIol(token: () => throw new HttpRequestException($"connection reset; body=password={Password}"));

        var error = await Assert.ThrowsAsync<ValidationException>(() => iol.FetchAsync(user.Id));

        Assert.Equal(0, await FailuresAsync(user.Id));
        Assert.Contains(nameof(HttpRequestException), iol.Logger.All);
        AssertNoSecrets(iol, error: error);
    }

    [Fact]
    public async Task FetchFromIol_LoginTimeout_ThrowsValidation()
    {
        var user = await api.CreateUserAsync();
        await user.CreateGroupAndHoldingAsync();
        await using var iol = CreateIol(token: () => throw new TaskCanceledException("timeout"));

        await Assert.ThrowsAsync<ValidationException>(() => iol.FetchAsync(user.Id));

        Assert.Equal(0, await FailuresAsync(user.Id));
    }

    [Theory]
    [InlineData("""{"token_type": "bearer"}""")]
    [InlineData("""{"access_token": ""}""")]
    [InlineData("""{"access_token": null}""")]
    [InlineData("""{}""")]
    public async Task FetchFromIol_TokenWithoutAccessToken_ThrowsValidation(string body)
    {
        var user = await api.CreateUserAsync();
        await user.CreateGroupAndHoldingAsync();
        await using var iol = CreateIol(token: () => StubHandler.Json(body));

        await Assert.ThrowsAsync<ValidationException>(() => iol.FetchAsync(user.Id));

        Assert.Empty(iol.QuoteRequests);
    }

    [Fact]
    public async Task FetchFromIol_TokenResponseNotJson_ThrowsValidation()
    {
        var user = await api.CreateUserAsync();
        await user.CreateGroupAndHoldingAsync();
        await using var iol = CreateIol(token: () => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<html>Mantenimiento</html>", System.Text.Encoding.UTF8, "text/html"),
        });

        await Assert.ThrowsAsync<ValidationException>(() => iol.FetchAsync(user.Id));
    }

    [Fact]
    public async Task FetchFromIol_AccessTokenNotAString_ThrowsValidation()
    {
        var user = await api.CreateUserAsync();
        await user.CreateGroupAndHoldingAsync();
        await using var iol = CreateIol(token: () => StubHandler.Json("""{"access_token": 12345}"""));

        await Assert.ThrowsAsync<ValidationException>(() => iol.FetchAsync(user.Id));
    }

    // ---- Quotes ----

    [Fact]
    public async Task FetchFromIol_UnknownSymbol_IsReportedAndTheRestUpdated()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();
        var known = await user.CreateHoldingAsync(group.Id, ticker: "GGAL", priceArs: 1);
        var unknown = await user.CreateHoldingAsync(group.Id, ticker: "NOPE", priceArs: 2);
        await using var iol = CreateIol(new() { ["GGAL"] = () => Quote(10) });

        var result = await iol.FetchAsync(user.Id);

        Assert.Equal("GGAL", Assert.Single(result.Updated).Ticker);
        var miss = Assert.Single(result.NotFound);
        Assert.Equal("NOPE", miss.Ticker);
        Assert.Equal("NOPE", miss.Symbol);
        Assert.Equal("IOL no conoce ese símbolo", miss.Reason);
        var stored = (await user.GetPortfolioAsync()).Groups.Single().Holdings.ToDictionary(h => h.Id);
        Assert.Equal(10m, stored[known.Id].PriceArs);
        Assert.Equal(2m, stored[unknown.Id].PriceArs);
    }

    [Fact]
    public async Task FetchFromIol_UnknownSymbol_IsAskedOnEveryMarketBeforeGivingUp()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, ticker: "NOPE");
        await using var iol = CreateIol();

        var result = await iol.FetchAsync(user.Id);

        Assert.Equal("IOL no conoce ese símbolo", Assert.Single(result.NotFound).Reason);
        Assert.Equal(["bCBA", "nYSE", "nASDAQ", "aMEX"], iol.QuoteRequests.Select(r => MarketOf(r.Uri)));
        Assert.All(iol.QuoteRequests, r => Assert.Equal("NOPE", SymbolOf(r.Uri)));
    }

    // IEF, PDBC, TLT and URTH: US ETFs that BYMA doesn't list. Each is found on the US market
    // that has it, quoted in dollars, and converted at the CCL.
    [Theory]
    [InlineData("TLT", "nASDAQ")]
    [InlineData("IEF", "nASDAQ")]
    [InlineData("PDBC", "nASDAQ")]
    [InlineData("URTH", "nYSE")]
    [InlineData("XYZ", "aMEX")]
    public async Task FetchFromIol_UsEtfNotOnByma_IsFoundOnItsUsMarketInDollars(string ticker, string market)
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, ticker: ticker, priceArs: 1);
        await using var iol = CreateIol(new() { [$"{market}/{ticker}"] = () => Quote(90.25m, "dolar_Estadounidense") });

        var result = await iol.FetchAsync(user.Id);

        Assert.Empty(result.NotFound);
        var quote = Assert.Single(result.Updated);
        Assert.Equal(90.25m, quote.QuotedUsd);
        Assert.Equal(90.25m * 1200m, quote.PriceArs);
        Assert.Equal(90.25m, (await user.GetPortfolioAsync()).Groups.Single().Holdings.Single().PriceUsd);
        // Stops at the first market that knows it.
        Assert.Equal(market, MarketOf(iol.QuoteRequests.Last().Uri));
        Assert.Equal(Array.IndexOf(InvestmentQuoteService.IolMarkets, market) + 1, iol.QuoteRequests.Count());
    }

    [Fact]
    public async Task FetchFromIol_SymbolOnBymaAndInTheUs_KeepsTheBymaQuote()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, ticker: "SPY", priceArs: 1);
        await using var iol = CreateIol(new()
        {
            ["SPY"] = () => Quote(30_000),
            ["nYSE/SPY"] = () => Quote(600, "dolar_Estadounidense"),
        });

        var result = await iol.FetchAsync(user.Id);

        var quote = Assert.Single(result.Updated);
        Assert.Equal(30_000m, quote.PriceArs);
        Assert.Null(quote.QuotedUsd);
        Assert.Equal("bCBA", MarketOf(Assert.Single(iol.QuoteRequests).Uri));
    }

    [Fact]
    public async Task FetchFromIol_UsQuoteWithUnknownCurrency_IsTakenAsDollarsAndLogged()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, ticker: "TLT");
        await using var iol = CreateIol(new() { ["nASDAQ/TLT"] = () => Quote(88, "otra") });

        var result = await iol.FetchAsync(user.Id);

        var quote = Assert.Single(result.Updated);
        Assert.Equal(88m, quote.QuotedUsd);
        Assert.Equal(88m * 1200m, quote.PriceArs);
        Assert.Contains(iol.Logger.Entries, e => e.Level == Microsoft.Extensions.Logging.LogLevel.Warning && e.Text.Contains("TLT"));
    }

    // Only a 404 moves on: an error on BYMA is reported, not papered over with a US price.
    [Fact]
    public async Task FetchFromIol_BymaServerError_IsReportedWithoutTryingOtherMarkets()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, ticker: "SPY");
        await using var iol = CreateIol(new()
        {
            ["SPY"] = () => StubHandler.Status(HttpStatusCode.InternalServerError),
            ["nYSE/SPY"] = () => Quote(600, "dolar_Estadounidense"),
        });

        var result = await iol.FetchAsync(user.Id);

        Assert.Equal("IOL respondió 500", Assert.Single(result.NotFound).Reason);
        Assert.Single(iol.QuoteRequests);
    }

    [Fact]
    public async Task FetchFromIol_UsEtfOfAnotherUser_IsNotQuoted()
    {
        var owner = await api.CreateUserAsync();
        var ownerGroup = await owner.CreateGroupAsync();
        await owner.CreateHoldingAsync(ownerGroup.Id, ticker: "URTH", priceArs: 1);
        var caller = await api.CreateUserAsync();
        await caller.SetPortfolioAsync(1000);
        var group = await caller.CreateGroupAsync();
        await caller.CreateHoldingAsync(group.Id, ticker: "IEF", priceArs: 1);
        await using var iol = CreateIol(new()
        {
            ["nYSE/URTH"] = () => Quote(150, "dolar_Estadounidense"),
            ["nASDAQ/IEF"] = () => Quote(95, "dolar_Estadounidense"),
        });

        var result = await iol.FetchAsync(caller.Id);

        Assert.Equal("IEF", Assert.Single(result.Updated).Ticker);
        Assert.DoesNotContain(iol.QuoteRequests, r => SymbolOf(r.Uri) == "URTH");
        Assert.Equal(1m, (await owner.GetPortfolioAsync()).Groups.Single().Holdings.Single().PriceArs);
    }

    [Theory]
    [InlineData("""{"ultimoPrecio": 0, "moneda": "peso_Argentino"}""")]
    [InlineData("""{"ultimoPrecio": -5, "moneda": "peso_Argentino"}""")]
    [InlineData("""{"moneda": "peso_Argentino"}""")]
    [InlineData("""{}""")]
    public async Task FetchFromIol_QuoteWithoutPrice_IsReportedAsNoPrice(string body)
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();
        var holding = await user.CreateHoldingAsync(group.Id, ticker: "GGAL", priceArs: 3);
        await using var iol = CreateIol(new() { ["GGAL"] = () => StubHandler.Json(body) });

        var result = await iol.FetchAsync(user.Id);

        Assert.Empty(result.Updated);
        Assert.Equal("IOL no tiene precio para ese símbolo", Assert.Single(result.NotFound).Reason);
        Assert.Equal(3m, (await user.GetPortfolioAsync()).Groups.Single().Holdings.Single(h => h.Id == holding.Id).PriceArs);
    }

    // IOL answering 200 with JSON of an unexpected shape is the same as no price for that
    // symbol: the rest of the holdings must still be updated.
    [Theory]
    [InlineData("""{"ultimoPrecio": "123", "moneda": "peso_Argentino"}""")]
    [InlineData("""{"ultimoPrecio": null}""")]
    [InlineData("""[]""")]
    [InlineData("\"text\"")]
    public async Task FetchFromIol_QuoteWithUnexpectedShape_IsReportedNotThrown(string body)
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, ticker: "WEIRD");
        await user.CreateHoldingAsync(group.Id, ticker: "GOOD");
        await using var iol = CreateIol(new() { ["WEIRD"] = () => StubHandler.Json(body), ["GOOD"] = () => Quote(10) });

        var result = await iol.FetchAsync(user.Id);

        Assert.Equal("GOOD", Assert.Single(result.Updated).Ticker);
        Assert.Equal("WEIRD", Assert.Single(result.NotFound).Ticker);
    }

    [Theory]
    [InlineData("""{"venta": "1200"}""")]
    [InlineData("""{"venta": null}""")]
    [InlineData("""[]""")]
    public async Task FetchFromIol_CclWithUnexpectedShape_UsesThePortfolioRate(string body)
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, ticker: "GGAL");
        await using var iol = CreateIol(new() { ["GGAL"] = () => Quote(10) }, dollar: () => StubHandler.Json(body));

        var result = await iol.FetchAsync(user.Id);

        Assert.Null(result.UsdRate);
        Assert.Single(result.Updated);
        Assert.Equal(1000m, (await user.GetPortfolioAsync()).UsdRate);
    }

    [Fact]
    public async Task FetchFromIol_QuoteServerError_IsReportedWithTheStatus()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, ticker: "GGAL");
        await using var iol = CreateIol(new() { ["GGAL"] = () => StubHandler.Status(HttpStatusCode.BadGateway) });

        var result = await iol.FetchAsync(user.Id);

        Assert.Equal("IOL respondió 502", Assert.Single(result.NotFound).Reason);
    }

    [Theory]
    [InlineData("network")]
    [InlineData("timeout")]
    [InlineData("json")]
    public async Task FetchFromIol_QuoteFails_IsReportedAsAnError(string failure)
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, ticker: "BAD");
        await user.CreateHoldingAsync(group.Id, ticker: "GOOD");
        await using var iol = CreateIol(new()
        {
            ["BAD"] = failure switch
            {
                "network" => () => throw new HttpRequestException("boom"),
                "timeout" => () => throw new TaskCanceledException("slow"),
                _ => () => StubHandler.Json("{not json"),
            },
            ["GOOD"] = () => Quote(10),
        });

        var result = await iol.FetchAsync(user.Id);

        Assert.Equal("GOOD", Assert.Single(result.Updated).Ticker);
        Assert.Equal("Error al consultar IOL", Assert.Single(result.NotFound).Reason);
        AssertNoSecrets(iol, result);
    }

    [Fact]
    public async Task FetchFromIol_QuotedInDollars_IsConvertedAtTheCcl()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, ticker: "AL30D", priceArs: 1);
        await using var iol = CreateIol(new() { ["AL30D"] = () => Quote(62.5m, "dolar_Estadounidense") },
            dollar: () => StubHandler.Json("""{"venta": 1210.5}"""));

        var result = await iol.FetchAsync(user.Id);

        var quote = Assert.Single(result.Updated);
        Assert.Equal(62.5m, quote.QuotedUsd);
        Assert.Equal(62.5m * 1210.5m, quote.PriceArs);
        var holding = (await user.GetPortfolioAsync()).Groups.Single().Holdings.Single();
        Assert.Equal(62.5m, holding.PriceUsd);
        Assert.Equal(1210.5m, result.UsdRate);
    }

    [Fact]
    public async Task FetchFromIol_UnknownCurrency_IsTakenAsPesosAndLogged()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, ticker: "ODD");
        await using var iol = CreateIol(new() { ["ODD"] = () => Quote(500, "euro") });

        var result = await iol.FetchAsync(user.Id);

        var quote = Assert.Single(result.Updated);
        Assert.Equal(500m, quote.PriceArs);
        Assert.Null(quote.QuotedUsd);
        Assert.Contains(iol.Logger.Entries, e => e.Level == Microsoft.Extensions.Logging.LogLevel.Warning && e.Text.Contains("ODD"));
    }

    [Fact]
    public async Task FetchFromIol_SymbolIsEscapedInTheUrl()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();
        // Saving validates the symbol, so a hostile one can only come from the database.
        const string hostile = "A/../B C?x=1#";
        await using (var db = api.CreateDbContext())
        {
            db.InvestmentHoldings.Add(new InvestmentHolding
            {
                Id = Guid.NewGuid(), UserId = user.Id, GroupId = group.Id, Ticker = "HOSTILE", MarketSymbol = hostile,
                TargetPercent = 0, PriceArs = 1, PriceUpdatedAt = DateTime.UtcNow, Quantity = 0, AverageCostUsd = 0,
            });
            await db.SaveChangesAsync();
        }
        await using var iol = CreateIol(new() { [hostile] = () => Quote(10) });

        var result = await iol.FetchAsync(user.Id);

        var request = Assert.Single(iol.QuoteRequests);
        Assert.Equal("iol.test", request.Uri.Host);
        Assert.Equal(7, request.Uri.Segments.Length); // "/", api/, v2/, bCBA/, Titulos/, {symbol}/, Cotizacion
        Assert.Equal("", request.Uri.Query);
        Assert.Equal("", request.Uri.Fragment);
        Assert.Equal(hostile, SymbolOf(request.Uri));
        Assert.EndsWith("/Cotizacion", request.Uri.AbsolutePath);
        Assert.Single(result.Updated);
    }

    // ---- Dollar ----

    [Theory]
    [InlineData("error")]
    [InlineData("network")]
    [InlineData("no-venta")]
    [InlineData("zero")]
    [InlineData("not-json")]
    public async Task FetchFromIol_CclUnavailable_UsesThePortfolioRate(string failure)
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, ticker: "GGAL", priceArs: 1);
        await user.CreateHoldingAsync(group.Id, ticker: "AL30D", priceArs: 1);
        await using var iol = CreateIol(new()
            {
                ["GGAL"] = () => Quote(5000),
                ["AL30D"] = () => Quote(60, "dolar_Estadounidense"),
            },
            dollar: failure switch
            {
                "error" => () => StubHandler.Status(HttpStatusCode.ServiceUnavailable),
                "network" => () => throw new HttpRequestException("down"),
                "no-venta" => () => StubHandler.Json("""{"compra": 1100}"""),
                "zero" => () => StubHandler.Json("""{"venta": 0}"""),
                _ => () => StubHandler.Json("<html/>"),
            });

        var result = await iol.FetchAsync(user.Id);

        Assert.Null(result.UsdRate);
        Assert.Equal(2, result.Updated.Count);
        Assert.Equal(60_000m, result.Updated.Single(q => q.Ticker == "AL30D").PriceArs);
        var portfolio = await user.GetPortfolioAsync();
        Assert.Equal(1000m, portfolio.UsdRate);
        Assert.Equal(60m, portfolio.Groups.Single().Holdings.Single(h => h.Ticker == "AL30D").PriceUsd);
    }

    [Fact]
    public async Task FetchFromIol_CclDownAndNoPortfolioRate_DollarQuoteIsReportedNotGuessed()
    {
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, ticker: "AL30D", priceArs: 1);
        await using var iol = CreateIol(new() { ["AL30D"] = () => Quote(60, "dolar_Estadounidense") },
            dollar: () => StubHandler.Status(HttpStatusCode.InternalServerError));

        var result = await iol.FetchAsync(user.Id);

        Assert.Empty(result.Updated);
        Assert.Equal("Cotiza en dólares y no hay dólar para convertirlo", Assert.Single(result.NotFound).Reason);
        Assert.Equal(1m, (await user.GetPortfolioAsync()).Groups.Single().Holdings.Single().PriceArs);
    }

    [Fact]
    public async Task FetchFromIol_NoPriceFoundButCclAvailable_StillUpdatesTheRate()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, ticker: "NOPE");
        await using var iol = CreateIol();

        var result = await iol.FetchAsync(user.Id);

        Assert.Empty(result.Updated);
        Assert.Equal(1200m, result.UsdRate);
        Assert.Equal(1200m, (await user.GetPortfolioAsync()).UsdRate);
    }

    // ---- Secrets and isolation ----

    [Fact]
    public async Task FetchFromIol_MixedOutcomes_NeverLogsOrReturnsThePassword()
    {
        var user = await api.CreateUserAsync();
        await user.SetPortfolioAsync(1000);
        var group = await user.CreateGroupAsync();
        foreach (var t in new[] { "OK1", "MISS", "ERR", "ODD", "USD1" })
            await user.CreateHoldingAsync(group.Id, ticker: t);
        await using var iol = CreateIol(new()
            {
                ["OK1"] = () => Quote(1),
                ["ERR"] = () => throw new HttpRequestException(Password),
                ["ODD"] = () => Quote(2, "yen"),
                ["USD1"] = () => Quote(3, "dolar_Estadounidense"),
            },
            dollar: () => throw new HttpRequestException(Password));

        var result = await iol.FetchAsync(user.Id);

        Assert.NotEmpty(iol.Logger.Entries);
        AssertNoSecrets(iol, result);
        Assert.DoesNotContain(Username, iol.Logger.All);
    }

    [Fact]
    public async Task FetchFromIol_OnlyTouchesTheCallersHoldings()
    {
        var other = await api.CreateUserAsync();
        var (_, othersHolding) = await other.CreateGroupAndHoldingAsync(priceArs: 777);
        var user = await api.CreateUserAsync();
        var group = await user.CreateGroupAsync();
        await user.CreateHoldingAsync(group.Id, ticker: "MINE");
        await using var iol = CreateIol(new()
        {
            ["MINE"] = () => Quote(10),
            [othersHolding.Ticker] = () => Quote(1),
        });

        var result = await iol.FetchAsync(user.Id);

        Assert.Equal("MINE", Assert.Single(result.Updated).Ticker);
        Assert.DoesNotContain(iol.QuoteRequests, r => SymbolOf(r.Uri) == othersHolding.Ticker);
        var othersPortfolio = await other.GetPortfolioAsync();
        Assert.Equal(777m, othersPortfolio.Groups.Single().Holdings.Single().PriceArs);
        Assert.Equal(1000m, othersPortfolio.UsdRate);
    }
}
