using System.Text.Json;
using api.Services;
using static api.Services.InvestmentQuoteService;

namespace api.Tests;

// The currency of an IOL quote (InvestmentQuoteService.QuoteCurrency), from its "moneda".
public class QuoteCurrencyTests
{
    private static IolCurrency Currency(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return InvestmentQuoteService.QuoteCurrency(doc.RootElement);
    }

    // Trimmed from the real responses for IOLDOLD and GGAL.
    [Fact]
    public void Dollar() =>
        Assert.Equal(IolCurrency.Usd, Currency("""{"ultimoPrecio": 1.087375, "moneda": "dolar_Estadounidense", "descripcionTitulo": "IOL Dólar Ahorro Plus"}"""));

    [Fact]
    public void Peso() =>
        Assert.Equal(IolCurrency.Ars, Currency("""{"ultimoPrecio": 4782.5, "moneda": "peso_Argentino", "descripcionTitulo": "Grupo Financiero Galicia S.A"}"""));

    [Theory]
    [InlineData("""{"ultimoPrecio": 100}""")]
    [InlineData("""{"ultimoPrecio": 100, "moneda": null}""")]
    [InlineData("""{"ultimoPrecio": 100, "moneda": 1}""")]
    [InlineData("""{"ultimoPrecio": 100, "moneda": "euro"}""")]
    public void MissingOrOther_IsUnknown(string json) => Assert.Equal(IolCurrency.Unknown, Currency(json));
}
