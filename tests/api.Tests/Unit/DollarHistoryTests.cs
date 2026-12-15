using System.Text.Json;
using api.Exceptions;
using api.Services;

namespace api.Tests;

// The daily dollar series behind "Recalcular con dólar MEP": parsing argentinadatos.com's
// answer and picking the rate of a date (InvestmentRateService.ParseSeries / RateOn).
public class DollarHistoryTests
{
    private static readonly List<(DateOnly Date, decimal Rate)> Series =
    [
        (new DateOnly(2026, 3, 2), 1250m),
        (new DateOnly(2026, 3, 6), 1260m),
        (new DateOnly(2026, 3, 9), 1280m),
    ];

    [Theory]
    [InlineData(2026, 3, 2, 1250)]  // exact first day
    [InlineData(2026, 3, 6, 1260)]  // exact
    [InlineData(2026, 3, 7, 1260)]  // Saturday: Friday's
    [InlineData(2026, 3, 8, 1260)]  // Sunday: Friday's
    [InlineData(2026, 3, 4, 1250)]  // holiday gap: last day before
    [InlineData(2026, 12, 15, 1280)] // after the last day: the last one
    public void RateOn_TakesThatDayOrTheLastOneBefore(int y, int m, int d, decimal expected)
    {
        Assert.Equal(expected, InvestmentRateService.RateOn(Series, new DateOnly(y, m, d), "MEP"));
    }

    [Fact]
    public void RateOn_BeforeTheFirstDay_ThrowsWithTheDate()
    {
        var ex = Assert.Throws<ValidationException>(() =>
            InvestmentRateService.RateOn(Series, new DateOnly(2026, 3, 1), "MEP"));
        Assert.Contains("01/03/2026", ex.Message);
        Assert.Contains("MEP", ex.Message);
    }

    [Fact]
    public void RateOn_EmptySeries_Throws()
    {
        Assert.Throws<ValidationException>(() => InvestmentRateService.RateOn([], new DateOnly(2026, 3, 1), "CCL"));
    }

    [Fact]
    public void ParseSeries_UsesTheSellRateAndSortsByDate()
    {
        var series = InvestmentRateService.ParseSeries("""
            [
              {"casa": "bolsa", "compra": 1290, "venta": 1300.5, "fecha": "2026-03-10"},
              {"casa": "bolsa", "compra": 1240, "venta": 1250, "fecha": "2026-03-02"}
            ]
            """);

        Assert.Equal([(new DateOnly(2026, 3, 2), 1250m), (new DateOnly(2026, 3, 10), 1300.5m)], series);
    }

    [Fact]
    public void ParseSeries_SkipsUnusableEntries()
    {
        var series = InvestmentRateService.ParseSeries("""
            [
              {"venta": 1250, "fecha": "2026-03-02"},
              {"venta": 1250},
              {"fecha": "2026-03-03"},
              {"venta": "1250", "fecha": "2026-03-04"},
              {"venta": 1250, "fecha": "04/03/2026"},
              {"venta": 0, "fecha": "2026-03-05"},
              {"venta": -1, "fecha": "2026-03-06"},
              {"venta": 1e20, "fecha": "2026-03-09"},
              null,
              7
            ]
            """);

        Assert.Equal([(new DateOnly(2026, 3, 2), 1250m)], series);
    }

    [Theory]
    [InlineData("""{"venta": 1250}""")]
    [InlineData("not json")]
    public void ParseSeries_NotAnArray_Throws(string json)
    {
        Assert.ThrowsAny<JsonException>(() => InvestmentRateService.ParseSeries(json));
    }
}
