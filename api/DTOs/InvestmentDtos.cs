using api.Models.Enums;

namespace api.DTOs;

public class InvestmentPortfolioDto
{
    public required decimal TargetAmountUsd { get; set; }
    public required decimal UsdRate { get; set; }
    // False while the history is still in CCL dollars and needs recalculating (rebase-mep).
    public bool UsesMepRate { get; set; } = true;
    public required DateTime? UpdatedAt { get; set; }
    public required List<InvestmentGroupDto> Groups { get; set; }
    // Sum of every holding's target percent; it should be 100.
    public required decimal TargetPercent { get; set; }
    public required decimal ValueUsd { get; set; }
    public required decimal CostUsd { get; set; }
    public required decimal GainUsd { get; set; }
    public required decimal GainPercent { get; set; }
    // Total return = unrealized gain (GainUsd) + realized gains - trading costs + income
    // collected; its percent is over everything ever invested (costs included). The PPC, the
    // cost and both gains leave the costs out, like the broker.
    public required decimal RealizedGainUsd { get; set; }
    public required decimal IncomeUsd { get; set; }
    public required decimal InvestedUsd { get; set; }
    public required decimal FeesUsd { get; set; }
    public required decimal TotalReturnUsd { get; set; }
    public required decimal TotalReturnPercent { get; set; }
    // Sum of the holdings' PriceChangeUsd, over the value they had at their previous prices.
    // Holdings without a previous price are left out; null when none has one.
    public decimal? PriceChangeUsd { get; set; }
    public decimal? PriceChangePercent { get; set; }
}

public class InvestmentGroupDto
{
    public required Guid Id { get; set; }
    public required string Name { get; set; }
    public required string Color { get; set; }
    public required int SortOrder { get; set; }
    public required bool AllowFractional { get; set; }
    public required List<InvestmentHoldingDto> Holdings { get; set; }
    public required decimal TargetPercent { get; set; }
    public required decimal TargetAmountUsd { get; set; }
    public required decimal ValueUsd { get; set; }
    public required decimal ActualPercent { get; set; }
    public required decimal CostUsd { get; set; }
    public required decimal GainUsd { get; set; }
    public required decimal GainPercent { get; set; }
    // Total return = unrealized gain (GainUsd) + realized gains - trading costs + income
    // collected; its percent is over everything ever invested (costs included). The PPC, the
    // cost and both gains leave the costs out, like the broker.
    public required decimal RealizedGainUsd { get; set; }
    public required decimal IncomeUsd { get; set; }
    public required decimal InvestedUsd { get; set; }
    public required decimal FeesUsd { get; set; }
    public required decimal TotalReturnUsd { get; set; }
    public required decimal TotalReturnPercent { get; set; }
    // Sum of the holdings' PriceChangeUsd, over the value they had at their previous prices.
    // Holdings without a previous price are left out; null when none has one.
    public decimal? PriceChangeUsd { get; set; }
    public decimal? PriceChangePercent { get; set; }
}

public class InvestmentHoldingDto
{
    public required Guid Id { get; set; }
    public required Guid GroupId { get; set; }
    public required string Ticker { get; set; }
    public required string? MarketSymbol { get; set; }
    public required bool AutoPrice { get; set; }
    // Archived holdings don't count toward the target percents (TargetAmountUsd is 0).
    public required bool Archived { get; set; }
    public required DateTime? ArchivedAt { get; set; }
    public required decimal TargetPercent { get; set; }
    public required decimal TargetAmountUsd { get; set; }
    public required decimal Quantity { get; set; }
    public required decimal AverageCostUsd { get; set; }
    public required decimal PriceArs { get; set; }
    public required decimal PriceUsd { get; set; }
    public required DateTime PriceUpdatedAt { get; set; }
    // Movement since the previous price (see InvestmentHolding.PreviousPriceArs); all null
    // when there's none. The change in USD is what the app values in, so a rise in pesos can
    // be a fall in dollars when the MEP rose more. PriceChangeUsd is over the current quantity.
    public decimal? PreviousPriceArs { get; set; }
    public decimal? PreviousPriceUsd { get; set; }
    public DateTime? PreviousPriceAt { get; set; }
    public decimal? PriceChangePercent { get; set; }
    public decimal? PriceChangePercentArs { get; set; }
    public decimal? PriceChangeUsd { get; set; }
    public required decimal ValueUsd { get; set; }
    public required decimal ActualPercent { get; set; }
    public required decimal CostUsd { get; set; }
    public required decimal GainUsd { get; set; }
    public required decimal GainPercent { get; set; }
    // Total return = unrealized gain (GainUsd) + realized gains - trading costs + income
    // collected; its percent is over everything ever invested (costs included). The PPC, the
    // cost and both gains leave the costs out, like the broker.
    public required decimal RealizedGainUsd { get; set; }
    public required decimal IncomeUsd { get; set; }
    public required decimal InvestedUsd { get; set; }
    public required decimal FeesUsd { get; set; }
    public required decimal TotalReturnUsd { get; set; }
    public required decimal TotalReturnPercent { get; set; }
}

public class UpdatePortfolioRequestDto
{
    public required decimal TargetAmountUsd { get; set; }
    public required decimal UsdRate { get; set; }
}

public class InvestmentGroupRequestDto
{
    public required string Name { get; set; }
    public required string Color { get; set; }
    public bool AllowFractional { get; set; }
}

// Quantity and PPC aren't part of it: they come from the trades. A new holding can bring
// its first buy along.
public class InvestmentHoldingRequestDto
{
    public required Guid GroupId { get; set; }
    public required string Ticker { get; set; }
    public string? MarketSymbol { get; set; }
    public bool AutoPrice { get; set; } = true;
    public required decimal TargetPercent { get; set; }
    public required decimal PriceArs { get; set; }
    public TradeInputDto? InitialTrade { get; set; }
}

public class TradeInputDto
{
    // Defaults to today (Argentina).
    public DateOnly? Date { get; set; }
    public required InvestmentTradeType Type { get; set; }
    public required decimal Quantity { get; set; }
    public required decimal PriceArs { get; set; }
    public required decimal UsdRate { get; set; }
    // Commission, market fees and VAT together, as charged by the broker.
    public decimal FeeArs { get; set; }
}

public class InvestmentTradeRequestDto : TradeInputDto
{
    public required Guid HoldingId { get; set; }
}

public class InvestmentIncomeRequestDto
{
    public required Guid HoldingId { get; set; }
    public DateOnly? Date { get; set; }
    public required InvestmentIncomeType Type { get; set; }
    public required decimal Amount { get; set; }
    // "USD" or "ARS"; ARS needs the rate of the day to be stored in USD.
    public required string Currency { get; set; }
    public decimal? UsdRate { get; set; }
}

public class InvestmentTradeDto
{
    public required Guid Id { get; set; }
    public required Guid HoldingId { get; set; }
    public required string Ticker { get; set; }
    public required DateOnly Date { get; set; }
    public required InvestmentTradeType Type { get; set; }
    public required decimal Quantity { get; set; }
    public required decimal? PriceArs { get; set; }
    public required decimal? UsdRate { get; set; }
    public required decimal PriceUsd { get; set; }
    public required decimal FeeArs { get; set; }
    public required decimal FeeUsd { get; set; }
    public required bool IsInitial { get; set; }
}

public class InvestmentIncomeDto
{
    public required Guid Id { get; set; }
    public required Guid HoldingId { get; set; }
    public required string Ticker { get; set; }
    public required DateOnly Date { get; set; }
    public required InvestmentIncomeType Type { get; set; }
    public required decimal AmountUsd { get; set; }
    public required decimal? AmountArs { get; set; }
    public required decimal? UsdRate { get; set; }
}

public class InvestmentActivityDto
{
    public required List<InvestmentTradeDto> Trades { get; set; }
    public required List<InvestmentIncomeDto> Incomes { get; set; }
}

public class UpdateInvestmentPricesRequestDto
{
    public required decimal UsdRate { get; set; }
    public required List<InvestmentPriceDto> Prices { get; set; }
}

public class InvestmentPriceDto
{
    public required Guid HoldingId { get; set; }
    public required decimal PriceArs { get; set; }
}

public class InvestmentSnapshotDto
{
    public required DateOnly Date { get; set; }
    public required decimal UsdRate { get; set; }
    public required decimal ValueUsd { get; set; }
    public required decimal CostUsd { get; set; }
    public required decimal RealizedGainUsd { get; set; }
    public required decimal IncomeUsd { get; set; }
    public required decimal InvestedUsd { get; set; }
    // Zero in snapshots from before the costs were apart: their cost already includes them.
    public required decimal FeesUsd { get; set; }
    public required List<InvestmentSnapshotGroupDto> Groups { get; set; }
}

public class InvestmentSnapshotGroupDto
{
    public required string Name { get; set; }
    public required string Color { get; set; }
    public required decimal ValueUsd { get; set; }
    public required decimal CostUsd { get; set; }
}

public class SimulateContributionRequestDto
{
    public required decimal Amount { get; set; }
    // "USD" or "ARS"; ARS is converted at the portfolio's dollar rate.
    public required string Currency { get; set; }
}

public class ContributionPlanDto
{
    public required decimal AmountUsd { get; set; }
    public required decimal UsdRate { get; set; }
    public required decimal InvestedUsd { get; set; }
    public required decimal LeftoverUsd { get; set; }
    public required List<ContributionLineDto> Lines { get; set; }
}

public class ContributionLineDto
{
    public required Guid HoldingId { get; set; }
    public required string Ticker { get; set; }
    public required decimal Units { get; set; }
    public required decimal AmountUsd { get; set; }
    public required decimal AmountArs { get; set; }
    public required decimal TargetPercent { get; set; }
    public required decimal PercentAfter { get; set; }
}

// IOL credentials are used for this one request to get a token and are never stored or logged.
public class IolQuotesRequestDto
{
    public required string Username { get; set; }
    public required string Password { get; set; }
}

public class QuotesResultDto
{
    public required List<QuoteDto> Updated { get; set; }
    public required List<QuoteMissDto> NotFound { get; set; }
    // Null when the dollar couldn't be fetched (the previous rate is kept).
    public required decimal? UsdRate { get; set; }
    public required InvestmentPortfolioDto Portfolio { get; set; }
}

public class QuoteDto
{
    // To find the holding (and its price change) in the returned portfolio.
    public required Guid HoldingId { get; set; }
    public required string Ticker { get; set; }
    public required string Symbol { get; set; }
    public required decimal PriceArs { get; set; }
    // Set when IOL quoted it in dollars: the price as quoted (PriceArs is it at the MEP).
    public decimal? QuotedUsd { get; set; }
}

public class QuoteMissDto
{
    public required string Ticker { get; set; }
    public required string Symbol { get; set; }
    public required string Reason { get; set; }
}

// What "Recalcular con dólar MEP" changed: how many records of each kind it converted.
public class RebaseMepResultDto
{
    public required int TradesUpdated { get; set; }
    // Initial positions only had a USD cost: they were scaled by CCL/MEP of their date.
    public required int InitialPositionsUpdated { get; set; }
    public required int IncomesUpdated { get; set; }
    public required int SnapshotsUpdated { get; set; }
    // Today's MEP, now the portfolio's rate.
    public required decimal UsdRate { get; set; }
    public required InvestmentPortfolioDto Portfolio { get; set; }
}

// "Ajustar PPC al broker": the PPC (in USD) the broker shows for each holding.
public class SetBrokerPpcRequestDto
{
    public required List<BrokerPpcDto> Items { get; set; }
}

public class BrokerPpcDto
{
    public required Guid HoldingId { get; set; }
    public required decimal AverageCostUsd { get; set; }
    // The quantity the broker shows; when given it must match the app's.
    public decimal? Quantity { get; set; }
}
