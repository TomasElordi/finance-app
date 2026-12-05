using api.DTOs;
using api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace api.Controllers;

[Authorize]
[Route("api/report")]
public class ReportController(IReportService reportService) : ApiControllerBase
{
    [HttpGet("income-statement")]
    [ProducesResponseType(typeof(ApiResponse<IncomeStatementDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetIncomeStatement([FromQuery] int year, [FromQuery] int month) =>
        Ok(ApiResponse<IncomeStatementDto>.Ok(await reportService.GetIncomeStatementAsync(UserId, year, month)));

    [HttpGet("balance-sheet")]
    [ProducesResponseType(typeof(ApiResponse<BalanceSheetDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetBalanceSheet([FromQuery] int year) =>
        Ok(ApiResponse<BalanceSheetDto>.Ok(await reportService.GetBalanceSheetAsync(UserId, year)));

    [HttpGet("expense-trend")]
    [ProducesResponseType(typeof(ApiResponse<List<MonthlyAmountDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetExpenseTrend([FromQuery] int year, [FromQuery] int month, [FromQuery] int months = 12, [FromQuery] Guid? accountId = null, [FromQuery] Guid? groupId = null) =>
        Ok(ApiResponse<List<MonthlyAmountDto>>.Ok(await reportService.GetExpenseTrendAsync(UserId, year, month, months, accountId, groupId)));

    [HttpGet("account-movements")]
    [ProducesResponseType(typeof(ApiResponse<List<AccountMovementDto>>), StatusCodes.Status200OK)]
    // Of one account (accountId) or of every account of a rubro (groupId).
    public async Task<IActionResult> GetAccountMovements([FromQuery] Guid? accountId, [FromQuery] int year, [FromQuery] int month, [FromQuery] Guid? groupId = null) =>
        Ok(ApiResponse<List<AccountMovementDto>>.Ok(await reportService.GetAccountMovementsAsync(UserId, accountId, groupId, year, month)));
}
