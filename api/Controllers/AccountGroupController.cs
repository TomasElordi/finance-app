using api.DTOs;
using api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace api.Controllers;

// Rubros: the groups that accounts belong to.
[Authorize]
[Route("api/account-group")]
public class AccountGroupController(IAccountService accountService) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<GetAccountGroupsResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get() =>
        Ok(ApiResponse<GetAccountGroupsResponseDto>.Ok(new GetAccountGroupsResponseDto { Groups = await accountService.GetGroupsAsync(UserId) }));

    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<AccountGroupResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Post([FromBody] PostAccountGroupRequestDto dto) =>
        Ok(ApiResponse<AccountGroupResponseDto>.Ok(await accountService.CreateGroupAsync(UserId, dto)));

    [HttpPut("{id}")]
    [ProducesResponseType(typeof(ApiResponse<AccountGroupResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Put([FromRoute] Guid id, [FromBody] PutAccountGroupRequestDto dto) =>
        Ok(ApiResponse<AccountGroupResponseDto>.Ok(await accountService.RenameGroupAsync(UserId, id, dto)));

    // Marks an Asset rubro as cash (Disponibilidades) for the cash flow, or unmarks it.
    [HttpPut("{id}/cash")]
    [ProducesResponseType(typeof(ApiResponse<AccountGroupResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> PutCash([FromRoute] Guid id, [FromBody] PutAccountGroupCashRequestDto dto) =>
        Ok(ApiResponse<AccountGroupResponseDto>.Ok(await accountService.SetGroupIsCashAsync(UserId, id, dto.IsCash)));

    // Moves the rubro's accounts into the target rubro and deletes it.
    [HttpPost("{id}/merge")]
    [ProducesResponseType(typeof(ApiResponse<AccountGroupResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Merge([FromRoute] Guid id, [FromBody] MergeAccountGroupRequestDto dto) =>
        Ok(ApiResponse<AccountGroupResponseDto>.Ok(await accountService.MergeGroupAsync(UserId, id, dto.TargetGroupId)));

    // Only an empty rubro can be archived.
    [HttpPost("{id}/archive")]
    [ProducesResponseType(typeof(ApiResponse<AccountGroupResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Archive([FromRoute] Guid id) =>
        Ok(ApiResponse<AccountGroupResponseDto>.Ok(await accountService.SetGroupArchivedAsync(UserId, id, true)));

    [HttpPost("{id}/unarchive")]
    [ProducesResponseType(typeof(ApiResponse<AccountGroupResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Unarchive([FromRoute] Guid id) =>
        Ok(ApiResponse<AccountGroupResponseDto>.Ok(await accountService.SetGroupArchivedAsync(UserId, id, false)));

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete([FromRoute] Guid id) =>
        await accountService.DeleteGroupAsync(UserId, id)
            ? NoContent()
            : NotFound(ApiResponse<AccountGroupResponseDto>.Fail("Rubro not found."));
}
