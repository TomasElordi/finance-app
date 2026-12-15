using api.DTOs;
using api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace api.Controllers;

[Authorize]
[Route("api/investments")]
public class InvestmentController(IInvestmentService investmentService,
    IInvestmentQuoteService quoteService, IInvestmentRateService rateService) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<InvestmentPortfolioDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPortfolio() =>
        Ok(ApiResponse<InvestmentPortfolioDto>.Ok(await investmentService.GetPortfolioAsync(UserId)));

    // months <= 0 returns the whole history.
    [HttpGet("history")]
    [ProducesResponseType(typeof(ApiResponse<List<InvestmentSnapshotDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetHistory([FromQuery] int months = 0) =>
        Ok(ApiResponse<List<InvestmentSnapshotDto>>.Ok(await investmentService.GetHistoryAsync(UserId, months)));

    // A what-if: nothing is saved.
    [HttpPost("simulate")]
    [ProducesResponseType(typeof(ApiResponse<ContributionPlanDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SimulateContribution([FromBody] SimulateContributionRequestDto request) =>
        Ok(ApiResponse<ContributionPlanDto>.Ok(await investmentService.SimulateContributionAsync(UserId, request)));

    [HttpPut("portfolio")]
    [ProducesResponseType(typeof(ApiResponse<InvestmentPortfolioDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdatePortfolio([FromBody] UpdatePortfolioRequestDto request) =>
        Ok(ApiResponse<InvestmentPortfolioDto>.Ok(await investmentService.UpdatePortfolioAsync(UserId, request)));

    [HttpPut("prices")]
    [ProducesResponseType(typeof(ApiResponse<InvestmentPortfolioDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdatePrices([FromBody] UpdateInvestmentPricesRequestDto request) =>
        Ok(ApiResponse<InvestmentPortfolioDto>.Ok(await investmentService.UpdatePricesAsync(UserId, request)));

    // Brings each holding's PPC to the broker's, rescaling its buys (InvestmentService.SetBrokerPpcAsync).
    [HttpPut("broker-ppc")]
    [ProducesResponseType(typeof(ApiResponse<InvestmentPortfolioDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetBrokerPpc([FromBody] SetBrokerPpcRequestDto request) =>
        Ok(ApiResponse<InvestmentPortfolioDto>.Ok(await investmentService.SetBrokerPpcAsync(UserId, request)));

    [HttpPost("groups")]
    [ProducesResponseType(typeof(ApiResponse<InvestmentGroupDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateGroup([FromBody] InvestmentGroupRequestDto request) =>
        Ok(ApiResponse<InvestmentGroupDto>.Ok(await investmentService.CreateGroupAsync(UserId, request)));

    [HttpPut("groups/{id}")]
    [ProducesResponseType(typeof(ApiResponse<InvestmentGroupDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateGroup([FromRoute] Guid id, [FromBody] InvestmentGroupRequestDto request) =>
        Ok(ApiResponse<InvestmentGroupDto>.Ok(await investmentService.UpdateGroupAsync(UserId, id, request)));

    [HttpDelete("groups/{id}")]
    public async Task<IActionResult> DeleteGroup([FromRoute] Guid id)
    {
        await investmentService.DeleteGroupAsync(UserId, id);
        return NoContent();
    }

    [HttpPost("holdings")]
    [ProducesResponseType(typeof(ApiResponse<InvestmentHoldingDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateHolding([FromBody] InvestmentHoldingRequestDto request) =>
        Ok(ApiResponse<InvestmentHoldingDto>.Ok(await investmentService.CreateHoldingAsync(UserId, request)));

    [HttpPut("holdings/{id}")]
    [ProducesResponseType(typeof(ApiResponse<InvestmentHoldingDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateHolding([FromRoute] Guid id, [FromBody] InvestmentHoldingRequestDto request) =>
        Ok(ApiResponse<InvestmentHoldingDto>.Ok(await investmentService.UpdateHoldingAsync(UserId, id, request)));

    [HttpDelete("holdings/{id}")]
    public async Task<IActionResult> DeleteHolding([FromRoute] Guid id)
    {
        await investmentService.DeleteHoldingAsync(UserId, id);
        return NoContent();
    }

    // Only a holding with no units left can be archived.
    [HttpPost("holdings/{id}/archive")]
    [ProducesResponseType(typeof(ApiResponse<InvestmentHoldingDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ArchiveHolding([FromRoute] Guid id) =>
        Ok(ApiResponse<InvestmentHoldingDto>.Ok(await investmentService.SetHoldingArchivedAsync(UserId, id, true)));

    [HttpPost("holdings/{id}/unarchive")]
    [ProducesResponseType(typeof(ApiResponse<InvestmentHoldingDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UnarchiveHolding([FromRoute] Guid id) =>
        Ok(ApiResponse<InvestmentHoldingDto>.Ok(await investmentService.SetHoldingArchivedAsync(UserId, id, false)));

    // All of the user's trades and income, or one holding's (holdingId).
    [HttpGet("activity")]
    [ProducesResponseType(typeof(ApiResponse<InvestmentActivityDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetActivity([FromQuery] Guid? holdingId) =>
        Ok(ApiResponse<InvestmentActivityDto>.Ok(await investmentService.GetActivityAsync(UserId, holdingId)));

    [HttpPost("trades")]
    [ProducesResponseType(typeof(ApiResponse<InvestmentHoldingDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> AddTrade([FromBody] InvestmentTradeRequestDto request) =>
        Ok(ApiResponse<InvestmentHoldingDto>.Ok(await investmentService.AddTradeAsync(UserId, request)));

    [HttpDelete("trades/{id}")]
    [ProducesResponseType(typeof(ApiResponse<InvestmentHoldingDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> DeleteTrade([FromRoute] Guid id) =>
        Ok(ApiResponse<InvestmentHoldingDto>.Ok(await investmentService.DeleteTradeAsync(UserId, id)));

    [HttpPost("incomes")]
    [ProducesResponseType(typeof(ApiResponse<InvestmentHoldingDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> AddIncome([FromBody] InvestmentIncomeRequestDto request) =>
        Ok(ApiResponse<InvestmentHoldingDto>.Ok(await investmentService.AddIncomeAsync(UserId, request)));

    [HttpDelete("incomes/{id}")]
    [ProducesResponseType(typeof(ApiResponse<InvestmentHoldingDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> DeleteIncome([FromRoute] Guid id) =>
        Ok(ApiResponse<InvestmentHoldingDto>.Ok(await investmentService.DeleteIncomeAsync(UserId, id)));

    // One-time move of the history from CCL to MEP dollars (InvestmentRateService).
    [HttpPost("rebase-mep")]
    [ProducesResponseType(typeof(ApiResponse<RebaseMepResultDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RebaseToMep() =>
        Ok(ApiResponse<RebaseMepResultDto>.Ok(await rateService.RebaseToMepAsync(UserId)));

    // The body carries the user's IOL credentials: used once for a token, never stored or logged.
    [HttpPost("quotes/iol")]
    [ProducesResponseType(typeof(ApiResponse<QuotesResultDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> FetchIolQuotes([FromBody] IolQuotesRequestDto request) =>
        Ok(ApiResponse<QuotesResultDto>.Ok(await quoteService.FetchFromIolAsync(UserId, request)));
}
