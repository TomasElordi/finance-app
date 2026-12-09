using api.DTOs;
using api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace api.Controllers;

[Authorize]
[Route("api/account")]
public class AccountController(IAccountService accountService) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<GetAccountsResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get()
    {
        var accounts = await accountService.GetAccountsAsync(UserId);
        return Ok(ApiResponse<GetAccountsResponseDto>.Ok(new GetAccountsResponseDto { Accounts = accounts }));
    }

    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<AccountResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Post([FromBody] PostAccountRequestDto dto) =>
        Ok(ApiResponse<AccountResponseDto>.Ok(await accountService.CreateAccountAsync(UserId, dto)));

    [HttpPut("{id}")]
    [ProducesResponseType(typeof(ApiResponse<AccountResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Put([FromRoute] Guid id, [FromBody] PutAccountRequestDto dto) =>
        Ok(ApiResponse<AccountResponseDto>.Ok(await accountService.UpdateAccountAsync(UserId, id, dto)));

    // Expense accounts: the day of the month its budget is usually paid, for the cash flow.
    [HttpPut("{id}/expected-day")]
    [ProducesResponseType(typeof(ApiResponse<AccountResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> PutExpectedDay([FromRoute] Guid id, [FromBody] PutExpectedDayRequestDto dto) =>
        Ok(ApiResponse<AccountResponseDto>.Ok(await accountService.SetExpectedDayAsync(UserId, id, dto.ExpectedDay)));

    // Only an account with a zero balance and no running card purchase can be archived.
    [HttpPost("{id}/archive")]
    [ProducesResponseType(typeof(ApiResponse<AccountResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Archive([FromRoute] Guid id) =>
        Ok(ApiResponse<AccountResponseDto>.Ok(await accountService.SetAccountArchivedAsync(UserId, id, true)));

    [HttpPost("{id}/unarchive")]
    [ProducesResponseType(typeof(ApiResponse<AccountResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Unarchive([FromRoute] Guid id) =>
        Ok(ApiResponse<AccountResponseDto>.Ok(await accountService.SetAccountArchivedAsync(UserId, id, false)));

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete([FromRoute] Guid id) =>
        await accountService.DeleteAccountAsync(UserId, id)
            ? NoContent()
            : NotFound(ApiResponse<AccountResponseDto>.Fail("Account not exists."));
}
