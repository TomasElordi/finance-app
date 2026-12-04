using api.DTOs;
using api.Infrastructure;
using api.Services;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace api.Controllers;

[Authorize]
[Route("api/shared-groups")]
public class SharedGroupController(ISharedGroupService service) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<List<SharedGroupSummaryDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetGroups() =>
        Ok(ApiResponse<List<SharedGroupSummaryDto>>.Ok(await service.GetGroupsAsync(UserId)));

    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<SharedGroupDetailDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateGroup([FromBody] SharedNameRequestDto request) =>
        Ok(ApiResponse<SharedGroupDetailDto>.Ok(await service.CreateGroupAsync(UserId, request)));

    [HttpPost("join")]
    [EnableRateLimiting(RateLimiting.Credentials)]
    [DurableRateLimit(RateLimiting.Join)]
    [ProducesResponseType(typeof(ApiResponse<SharedGroupDetailDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> JoinGroup([FromBody] JoinSharedGroupRequestDto request) =>
        Ok(ApiResponse<SharedGroupDetailDto>.Ok(await service.JoinGroupAsync(UserId, request)));

    [HttpGet("{groupId}")]
    [ProducesResponseType(typeof(ApiResponse<SharedGroupDetailDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetGroup([FromRoute] Guid groupId) =>
        Ok(ApiResponse<SharedGroupDetailDto>.Ok(await service.GetGroupAsync(UserId, groupId)));

    [HttpPut("{groupId}")]
    [ProducesResponseType(typeof(ApiResponse<SharedGroupDetailDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RenameGroup([FromRoute] Guid groupId, [FromBody] SharedNameRequestDto request) =>
        Ok(ApiResponse<SharedGroupDetailDto>.Ok(await service.RenameGroupAsync(UserId, groupId, request)));

    [HttpPost("{groupId}/invite-code")]
    [ProducesResponseType(typeof(ApiResponse<SharedGroupDetailDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RegenerateInviteCode([FromRoute] Guid groupId) =>
        Ok(ApiResponse<SharedGroupDetailDto>.Ok(await service.RegenerateInviteCodeAsync(UserId, groupId)));

    [HttpDelete("{groupId}/members/me")]
    public async Task<IActionResult> LeaveGroup([FromRoute] Guid groupId)
    {
        await service.LeaveGroupAsync(UserId, groupId);
        return NoContent();
    }

    [HttpDelete("{groupId}/members/{memberUserId:guid}")]
    [ProducesResponseType(typeof(ApiResponse<SharedGroupDetailDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RemoveMember([FromRoute] Guid groupId, [FromRoute] Guid memberUserId) =>
        Ok(ApiResponse<SharedGroupDetailDto>.Ok(await service.RemoveMemberAsync(UserId, groupId, memberUserId)));

    [HttpGet("{groupId}/period")]
    [ProducesResponseType(typeof(ApiResponse<SharedPeriodDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPeriod([FromRoute] Guid groupId, [FromQuery] int year, [FromQuery] int month) =>
        Ok(ApiResponse<SharedPeriodDto>.Ok(await service.GetPeriodAsync(UserId, groupId, year, month)));

    [HttpGet("{groupId}/trend")]
    [ProducesResponseType(typeof(ApiResponse<List<MonthlyAmountDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetTrend([FromRoute] Guid groupId, [FromQuery] int year, [FromQuery] int month, [FromQuery] int months = 12) =>
        Ok(ApiResponse<List<MonthlyAmountDto>>.Ok(await service.GetTrendAsync(UserId, groupId, year, month, months)));

    [HttpPost("{groupId}/expenses")]
    [ProducesResponseType(typeof(ApiResponse<SharedExpenseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateExpense([FromRoute] Guid groupId, [FromBody] SharedExpenseRequestDto request) =>
        Ok(ApiResponse<SharedExpenseDto>.Ok(await service.CreateExpenseAsync(UserId, groupId, request)));

    [HttpPut("{groupId}/expenses/{expenseId}")]
    [ProducesResponseType(typeof(ApiResponse<SharedExpenseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateExpense([FromRoute] Guid groupId, [FromRoute] Guid expenseId, [FromBody] SharedExpenseRequestDto request) =>
        Ok(ApiResponse<SharedExpenseDto>.Ok(await service.UpdateExpenseAsync(UserId, groupId, expenseId, request)));

    [HttpDelete("{groupId}/expenses/{expenseId}")]
    public async Task<IActionResult> DeleteExpense([FromRoute] Guid groupId, [FromRoute] Guid expenseId)
    {
        await service.DeleteExpenseAsync(UserId, groupId, expenseId);
        return NoContent();
    }

    [HttpPost("{groupId}/categories")]
    [ProducesResponseType(typeof(ApiResponse<SharedCategoryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateCategory([FromRoute] Guid groupId, [FromBody] SharedNameRequestDto request) =>
        Ok(ApiResponse<SharedCategoryDto>.Ok(await service.CreateCategoryAsync(UserId, groupId, request)));

    [HttpDelete("{groupId}/categories/{categoryId}")]
    public async Task<IActionResult> DeleteCategory([FromRoute] Guid groupId, [FromRoute] Guid categoryId)
    {
        await service.DeleteCategoryAsync(UserId, groupId, categoryId);
        return NoContent();
    }

    [HttpPost("{groupId}/settlements")]
    [ProducesResponseType(typeof(ApiResponse<SharedSettlementDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateSettlement([FromRoute] Guid groupId, [FromBody] SharedSettlementRequestDto request) =>
        Ok(ApiResponse<SharedSettlementDto>.Ok(await service.CreateSettlementAsync(UserId, groupId, request)));

    [HttpDelete("{groupId}/settlements/{settlementId}")]
    public async Task<IActionResult> DeleteSettlement([FromRoute] Guid groupId, [FromRoute] Guid settlementId)
    {
        await service.DeleteSettlementAsync(UserId, groupId, settlementId);
        return NoContent();
    }
}
