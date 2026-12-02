using api.DTOs;
using api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace api.Controllers;

[Authorize]
[Route("api/budget")]
public class BudgetController(IBudgetService budgetService) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<List<BudgetResponseDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get([FromQuery] int year, [FromQuery] int month) =>
        Ok(ApiResponse<List<BudgetResponseDto>>.Ok(await budgetService.GetBudgetsAsync(UserId, year, month)));

    [HttpPost("bulk")]
    [ProducesResponseType(typeof(ApiResponse<List<BudgetResponseDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> BulkUpsert([FromBody] List<UpsertBudgetRequestDto> items) =>
        Ok(ApiResponse<List<BudgetResponseDto>>.Ok(await budgetService.UpsertBudgetsAsync(UserId, items)));

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete([FromRoute] Guid id) =>
        await budgetService.DeleteBudgetAsync(UserId, id)
            ? NoContent()
            : NotFound(ApiResponse<object>.Fail("Budget not found."));

    [HttpPost("replicate-previous")]
    [ProducesResponseType(typeof(ApiResponse<List<BudgetResponseDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ReplicatePrevious([FromQuery] int year, [FromQuery] int month) =>
        Ok(ApiResponse<List<BudgetResponseDto>>.Ok(await budgetService.ReplicatePreviousMonthAsync(UserId, year, month)));

    [HttpGet("summary")]
    [ProducesResponseType(typeof(ApiResponse<List<BudgetSummaryItemDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSummary([FromQuery] int year, [FromQuery] int month) =>
        Ok(ApiResponse<List<BudgetSummaryItemDto>>.Ok(await budgetService.GetPeriodSummaryAsync(UserId, year, month)));

    [HttpGet("overview")]
    [ProducesResponseType(typeof(ApiResponse<BudgetOverviewDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetOverview([FromQuery] int year, [FromQuery] int month) =>
        Ok(ApiResponse<BudgetOverviewDto>.Ok(await budgetService.GetPeriodOverviewAsync(UserId, year, month)));
}
