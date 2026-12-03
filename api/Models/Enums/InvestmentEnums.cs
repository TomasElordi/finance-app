using api.Infrastructure;
using System.Text.Json.Serialization;

namespace api.Models.Enums;

// Serialized as strings everywhere, including MCP tool schemas and results.
[JsonConverter(typeof(StrictEnumConverter<InvestmentTradeType>))]
public enum InvestmentTradeType
{
    Buy,
    Sell
}

[JsonConverter(typeof(StrictEnumConverter<InvestmentIncomeType>))]
public enum InvestmentIncomeType
{
    Coupon,
    Dividend,
    Amortization
}
