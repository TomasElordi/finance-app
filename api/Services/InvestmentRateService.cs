using System.Globalization;
using System.Text.Json;
using api.Data;
using api.DTOs;
using api.Exceptions;
using api.Infrastructure;
using api.Models;
using Microsoft.EntityFrameworkCore;

namespace api.Services;

public interface IInvestmentRateService
{
    Task<RebaseMepResultDto> RebaseToMepAsync(Guid userId);
}

// The app used to value investments at the CCL and now uses the MEP (dólar bolsa). This
// moves a portfolio's history to the MEP of each date, from argentinadatos.com's daily
// series, once (InvestmentPortfolio.UsesMepRate):
// - Trades keep their ARS price, so their USD price and the PPC come out exact.
// - The initial position only has a USD cost: it's scaled by CCL/MEP of its date (an estimate).
// - Income paid in pesos is converted again; income in dollars stays.
// - Snapshots are scaled by their own rate over the MEP, so the chart doesn't jump.
public class InvestmentRateService(
    AppDbContext db,
    IInvestmentService investments,
    IHttpClientFactory httpClientFactory,
    TimeProvider clock,
    ILogger<InvestmentRateService> logger) : IInvestmentRateService
{
    public const string HistoryClient = "dolarHistory";
    private const string MepPath = "v1/cotizaciones/dolares/bolsa";
    private const string CclPath = "v1/cotizaciones/dolares/contadoconliqui";
    private const string FetchFailed = "No se pudo obtener el dólar histórico. Probá de nuevo en un rato.";

    public async Task<RebaseMepResultDto> RebaseToMepAsync(Guid userId)
    {
        var portfolio = await db.InvestmentPortfolios.FirstOrDefaultAsync(p => p.UserId == userId);
        if (portfolio == null || portfolio.UsesMepRate)
            throw new ConflictException("La cartera ya está en dólar MEP.");

        var holdings = await db.InvestmentHoldings
            .Where(h => h.UserId == userId)
            .Include(h => h.Trades)
            .ToListAsync();
        var incomes = await db.InvestmentIncomes
            .Where(i => i.UserId == userId && i.AmountArs != null)
            .ToListAsync();
        var snapshots = await db.InvestmentSnapshots
            .Where(s => s.UserId == userId)
            .Include(s => s.Groups)
            .ToListAsync();
        var trades = holdings.SelectMany(h => h.Trades).ToList();

        // Fetched before touching anything: if the provider fails, nothing changes.
        var mep = await FetchSeriesAsync(MepPath);
        var ccl = trades.Any(t => t.IsInitial) ? await FetchSeriesAsync(CclPath) : null;
        var today = ArgentinaTime.Today(clock);
        var latestMep = RateOn(mep, today, "MEP");

        int tradesUpdated = 0, initialUpdated = 0;
        foreach (var t in trades)
        {
            if (t.IsInitial)
            {
                var factor = RateOn(ccl!, t.Date, "CCL") / RateOn(mep, t.Date, "MEP");
                t.PriceUsd *= factor;
                t.FeeUsd *= factor;
                initialUpdated++;
            }
            else if (t.PriceArs is { } priceArs)
            {
                var rate = RateOn(mep, t.Date, "MEP");
                t.UsdRate = rate;
                t.PriceUsd = priceArs / rate;
                t.FeeUsd = t.FeeArs / rate;
                tradesUpdated++;
            }
        }

        foreach (var i in incomes)
        {
            var rate = RateOn(mep, i.Date, "MEP");
            i.UsdRate = rate;
            i.AmountUsd = i.AmountArs!.Value / rate;
        }

        foreach (var s in snapshots.Where(s => s.UsdRate > 0))
        {
            var rate = RateOn(mep, s.Date, "MEP");
            var factor = s.UsdRate / rate;
            s.UsdRate = rate;
            s.ValueUsd *= factor;
            s.CostUsd *= factor;
            s.RealizedGainUsd *= factor;
            s.IncomeUsd *= factor;
            s.InvestedUsd *= factor;
            s.FeesUsd *= factor;
            foreach (var g in s.Groups)
            {
                g.ValueUsd *= factor;
                g.CostUsd *= factor;
            }
        }

        foreach (var h in holdings)
        {
            if (h.PreviousUsdRate != null && h.PreviousPriceAt is { } at)
                h.PreviousUsdRate = RateOn(mep, ArgentinaTime.DayOf(at), "MEP");
            InvestmentService.Recalculate(h);
        }

        portfolio.UsesMepRate = true;
        // Saves everything above in one SaveChanges together with today's rate, and retakes
        // today's snapshot from the recalculated portfolio.
        var updated = await investments.UpdatePricesAsync(userId,
            new UpdateInvestmentPricesRequestDto { UsdRate = latestMep, Prices = [] });

        return new RebaseMepResultDto
        {
            TradesUpdated = tradesUpdated,
            InitialPositionsUpdated = initialUpdated,
            IncomesUpdated = incomes.Count,
            SnapshotsUpdated = snapshots.Count(s => s.UsdRate > 0),
            UsdRate = latestMep,
            Portfolio = updated,
        };
    }

    // The rate of a date: that day's, or the last business day's before it (weekends and
    // holidays have no quote). `series` is sorted by date.
    internal static decimal RateOn(IReadOnlyList<(DateOnly Date, decimal Rate)> series, DateOnly date, string name)
    {
        int lo = 0, hi = series.Count - 1, found = -1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (series[mid].Date <= date)
            {
                found = mid;
                lo = mid + 1;
            }
            else
                hi = mid - 1;
        }
        return found >= 0
            ? series[found].Rate
            : throw new ValidationException($"No hay dólar {name} para el {date:dd/MM/yyyy}.");
    }

    // The daily series as [{ "fecha": "yyyy-MM-dd", "venta": 1234.5, ... }], sorted by date.
    // Entries without a usable date or sell rate are skipped.
    internal static List<(DateOnly Date, decimal Rate)> ParseSeries(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
            throw new JsonException("Expected an array.");
        var series = new List<(DateOnly, decimal)>();
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object
                || !e.TryGetProperty("fecha", out var f) || f.ValueKind != JsonValueKind.String
                || !DateOnly.TryParseExact(f.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                || !e.TryGetProperty("venta", out var v) || v.ValueKind != JsonValueKind.Number
                || !v.TryGetDecimal(out var rate)
                || rate < InvestmentService.MinUsdRate || rate > Money.Max)
                continue;
            series.Add((date, rate));
        }
        return series.OrderBy(x => x.Item1).ToList();
    }

    private async Task<List<(DateOnly Date, decimal Rate)>> FetchSeriesAsync(string path)
    {
        try
        {
            var client = httpClientFactory.CreateClient(HistoryClient);
            var series = ParseSeries(await client.GetStringAsync(path));
            if (series.Count == 0)
                throw new JsonException("Empty series.");
            return series;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning("Dollar history request failed: {Type}", ex.GetType().Name);
            throw new ValidationException(FetchFailed);
        }
    }
}
