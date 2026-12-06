using System.Net;
using System.Text.Json;
using api.Data;
using api.DTOs;
using api.Exceptions;
using api.Models;
using Microsoft.EntityFrameworkCore;

namespace api.Services;

public interface IInvestmentQuoteService
{
    Task<QuotesResultDto> FetchFromIolAsync(Guid userId, IolQuotesRequestDto request);
}

// "Traer cotizaciones": last prices from InvertirOnline (BYMA, or the US markets for what
// only trades there) for the holdings with
// AutoPrice, and the CCL (contado con liquidación) dollar from dolarapi.com. IOL only offers a password grant whose
// token can operate the whole account, so the credentials are used for this request alone:
// nothing about them is stored, logged or returned.
public class InvestmentQuoteService(
    AppDbContext db,
    IInvestmentService investments,
    IHttpClientFactory httpClientFactory,
    ILogger<InvestmentQuoteService> logger) : IInvestmentQuoteService
{
    public const string IolClient = "iol";
    public const string DollarClient = "dolar";
    private const int MaxParallel = 5;
    // Rejected IOL logins allowed per user in the window before we stop asking IOL.
    internal const int MaxFailedLogins = 5;
    internal static readonly TimeSpan FailureWindow = TimeSpan.FromMinutes(15);

    public async Task<QuotesResultDto> FetchFromIolAsync(Guid userId, IolQuotesRequestDto request)
    {
        var username = request.Username?.Trim() ?? "";
        var password = request.Password ?? "";
        if (username.Length is 0 or > 200 || password.Length is 0 or > 200)
            throw new ValidationException("Ingresá tu usuario y contraseña de IOL.");

        var holdings = await db.InvestmentHoldings.AsNoTracking()
            .Where(h => h.UserId == userId && h.AutoPrice && h.ArchivedAt == null)
            .Select(h => new { h.Id, h.Ticker, Symbol = h.MarketSymbol ?? h.Ticker })
            .ToListAsync();
        if (holdings.Count == 0)
            throw new ValidationException("No holding has automatic prices enabled.");

        await EnsureLoginAllowedAsync(userId);
        var token = await GetIolTokenAsync(userId, username, password);

        var iol = httpClientFactory.CreateClient(IolClient);
        using var gate = new SemaphoreSlim(MaxParallel);
        var results = await Task.WhenAll(holdings.Select(async h =>
        {
            await gate.WaitAsync();
            try
            {
                var (price, inUsd, reason) = await GetIolLastPriceAsync(iol, token, h.Symbol);
                return (h.Id, h.Ticker, h.Symbol, Price: price, InUsd: inUsd, Reason: reason);
            }
            finally
            {
                gate.Release();
            }
        }));

        var usdRate = await GetCclRateAsync();
        var portfolio = await investments.GetPortfolioAsync(userId);
        // Prices are stored in ARS; one quoted in dollars (BYMA's "D" species) is converted at
        // the same rate the portfolio is valued at, so its USD price comes out exactly as quoted.
        var rate = usdRate ?? portfolio.UsdRate;
        var quotes = results.Select(r =>
        {
            if (r.Price is not > 0)
                return (r.Id, r.Ticker, r.Symbol, PriceArs: (decimal?)null, QuotedUsd: (decimal?)null, Reason: (string?)(r.Reason ?? "Sin precio"));
            if (!r.InUsd)
                return (r.Id, r.Ticker, r.Symbol, PriceArs: r.Price, QuotedUsd: null, Reason: null);
            return rate > 0
                ? (r.Id, r.Ticker, r.Symbol, PriceArs: r.Price * rate, QuotedUsd: r.Price, Reason: null)
                : (r.Id, r.Ticker, r.Symbol, PriceArs: null, QuotedUsd: null, Reason: "Cotiza en dólares y no hay dólar para convertirlo");
        }).ToList();
        var found = quotes.Where(q => q.PriceArs != null).ToList();
        if (found.Count > 0 || usdRate != null)
        {
            portfolio = await investments.UpdatePricesAsync(userId, new UpdateInvestmentPricesRequestDto
            {
                UsdRate = rate,
                Prices = found.Select(q => new InvestmentPriceDto { HoldingId = q.Id, PriceArs = q.PriceArs!.Value }).ToList(),
            });
        }

        return new QuotesResultDto
        {
            Updated = found
                .Select(q => new QuoteDto
                {
                    HoldingId = q.Id, Ticker = q.Ticker, Symbol = q.Symbol, PriceArs = q.PriceArs!.Value, QuotedUsd = q.QuotedUsd,
                })
                .OrderBy(q => q.Ticker).ToList(),
            NotFound = quotes.Where(q => q.PriceArs == null)
                .Select(q => new QuoteMissDto { Ticker = q.Ticker, Symbol = q.Symbol, Reason = q.Reason! })
                .OrderBy(q => q.Ticker).ToList(),
            UsdRate = usdRate,
            Portfolio = portfolio,
        };
    }

    // Checked before contacting IOL, so a run of wrong passwords stops here instead of
    // piling up rejected logins on the user's broker account.
    private async Task EnsureLoginAllowedAsync(Guid userId)
    {
        var since = DateTime.UtcNow - FailureWindow;
        var failures = await db.IolLoginFailures
            .Where(f => f.UserId == userId && f.CreatedAt > since)
            .OrderBy(f => f.CreatedAt)
            .Select(f => f.CreatedAt)
            .ToListAsync();
        if (failures.Count < MaxFailedLogins)
            return;
        // The oldest failure that still counts decides when a slot frees up.
        var wait = failures[^MaxFailedLogins] + FailureWindow - DateTime.UtcNow;
        var minutes = Math.Max(1, (int)Math.Ceiling(wait.TotalMinutes));
        throw new TooManyAttemptsException(
            $"Demasiados intentos fallidos con IOL. Para no bloquear tu cuenta, probá de nuevo en {minutes} minuto{(minutes == 1 ? "" : "s")}.");
    }

    private async Task RecordLoginFailureAsync(Guid userId)
    {
        var now = DateTime.UtcNow;
        db.IolLoginFailures.Add(new IolLoginFailure { Id = Guid.NewGuid(), UserId = userId, CreatedAt = now });
        await db.SaveChangesAsync();
        // Old rows are useless; keep the table small. Row level security limits this to the
        // user's own rows: other users' old ones go when they next fail.
        await db.IolLoginFailures.Where(f => f.UserId == userId && f.CreatedAt < now.AddDays(-1)).ExecuteDeleteAsync();
    }

    private async Task<string> GetIolTokenAsync(Guid userId, string username, string password)
    {
        var client = httpClientFactory.CreateClient(IolClient);
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["username"] = username,
            ["password"] = password,
            ["grant_type"] = "password",
        });
        HttpResponseMessage response;
        try
        {
            response = await client.PostAsync("token", content);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // Only the exception type: the request body holds the password.
            logger.LogWarning("IOL token request failed: {Type}", ex.GetType().Name);
            throw new ValidationException("No se pudo conectar con IOL. Probá de nuevo en un rato.");
        }
        using (response)
        {
            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                await RecordLoginFailureAsync(userId);
                throw new ValidationException("IOL rechazó el usuario o la contraseña (o la cuenta no tiene la API habilitada).");
            }
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("IOL token request returned {Status}", (int)response.StatusCode);
                throw new ValidationException("IOL no respondió correctamente. Probá de nuevo en un rato.");
            }
            JsonDocument json;
            try
            {
                json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            }
            catch (JsonException)
            {
                throw new ValidationException("IOL no devolvió un token.");
            }
            using (json)
            {
                return json.RootElement.ValueKind == JsonValueKind.Object &&
                       json.RootElement.TryGetProperty("access_token", out var t) &&
                       t.ValueKind == JsonValueKind.String && t.GetString() is { Length: > 0 } token
                    ? token
                    : throw new ValidationException("IOL no devolvió un token.");
            }
        }
    }

    // Markets asked in order. BYMA first, so a symbol listed there (a CEDEAR, a bond) keeps
    // its peso or "D" quote; a US ETF that only trades abroad (IEF, TLT, URTH...) is a 404
    // there and is found on the next ones. US markets quote in dollars.
    internal static readonly string[] IolMarkets = ["bCBA", "nYSE", "nASDAQ", "aMEX"];

    private async Task<(decimal? Price, bool InUsd, string? Reason)> GetIolLastPriceAsync(HttpClient client, string token, string symbol)
    {
        foreach (var market in IolMarkets)
        {
            var (found, price, inUsd, reason) = await GetIolLastPriceAsync(client, token, market, symbol);
            if (found)
                return (price, inUsd, reason);
        }
        return (null, false, "IOL no conoce ese símbolo");
    }

    // Found is false only for a 404, the one answer that sends us to the next market.
    private async Task<(bool Found, decimal? Price, bool InUsd, string? Reason)> GetIolLastPriceAsync(
        HttpClient client, string token, string market, string symbol)
    {
        // Symbols are validated on save (letters, digits, '.', '-'), but escape anyway.
        using var message = new HttpRequestMessage(HttpMethod.Get, $"api/v2/{market}/Titulos/{Uri.EscapeDataString(symbol)}/Cotizacion");
        message.Headers.Authorization = new("Bearer", token);
        try
        {
            using var response = await client.SendAsync(message);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return (false, null, false, null);
            if (!response.IsSuccessStatusCode)
                return (true, null, false, $"IOL respondió {(int)response.StatusCode}");
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            if (PositiveNumber(json.RootElement, "ultimoPrecio") is not { } price)
                return (true, null, false, "IOL no tiene precio para ese símbolo");
            var currency = QuoteCurrency(json.RootElement);
            if (currency == IolCurrency.Unknown)
            {
                // Outside BYMA everything trades in dollars; only BYMA can be pesos.
                var assumed = market == "bCBA" ? IolCurrency.Ars : IolCurrency.Usd;
                logger.LogWarning("IOL quote for {Symbol} on {Market} has an unknown currency; taken as {Currency}",
                    symbol, market, assumed == IolCurrency.Usd ? "dollars" : "pesos");
                currency = assumed;
            }
            return (true, price, currency == IolCurrency.Usd, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning("IOL quote for {Symbol} on {Market} failed: {Type}", symbol, market, ex.GetType().Name);
            return (true, null, false, "Error al consultar IOL");
        }
    }

    // A positive number at root.name, or null for any other shape: external APIs change, and
    // an unexpected answer must be reported per holding instead of failing the whole fetch.
    internal static decimal? PositiveNumber(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object &&
        root.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.Number &&
        value.TryGetDecimal(out var number) && number > 0
            ? number
            : null;

    internal enum IolCurrency { Ars, Usd, Unknown }

    // The quote's "moneda": "peso_Argentino" or "dolar_Estadounidense" (seen on GGAL and
    // IOLDOLD). Anything else is Unknown: the caller takes it as pesos on BYMA, dollars elsewhere.
    internal static IolCurrency QuoteCurrency(JsonElement quote)
    {
        if (!quote.TryGetProperty("moneda", out var m) || m.ValueKind != JsonValueKind.String)
            return IolCurrency.Unknown;
        return m.GetString() switch
        {
            "peso_Argentino" => IolCurrency.Ars,
            "dolar_Estadounidense" => IolCurrency.Usd,
            _ => IolCurrency.Unknown,
        };
    }

    // CCL (contado con liquidación) sell rate: the dollar the user values the portfolio at.
    private async Task<decimal?> GetCclRateAsync()
    {
        try
        {
            var client = httpClientFactory.CreateClient(DollarClient);
            using var json = JsonDocument.Parse(await client.GetStringAsync("v1/dolares/contadoconliqui"));
            return PositiveNumber(json.RootElement, "venta") is { } rate && rate >= InvestmentService.MinUsdRate ? rate : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning("Dollar rate request failed: {Type}", ex.GetType().Name);
            return null;
        }
    }
}
