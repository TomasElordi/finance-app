using api.DTOs;
using api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace api.Controllers;

// Day-by-day cash (the rubros marked as Disponibilidades): real up to today, projected after.
[Authorize]
[Route("api/cashflow")]
public class CashflowController(ICashflowService cashflow, ICashflowEventService events) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<CashflowDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get([FromQuery] int year, [FromQuery] int month) =>
        Ok(ApiResponse<CashflowDto>.Ok(await cashflow.GetAsync(UserId, year, month)));

    [HttpPut("settings")]
    [ProducesResponseType(typeof(ApiResponse<CashflowSettingsRequestDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> PutSettings([FromBody] CashflowSettingsRequestDto request) =>
        Ok(ApiResponse<CashflowSettingsRequestDto>.Ok(new CashflowSettingsRequestDto
        {
            CashCushion = await cashflow.SetCushionAsync(UserId, request.CashCushion)
        }));

    [HttpGet("events")]
    [ProducesResponseType(typeof(ApiResponse<List<CashflowEventResponseDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetEvents([FromQuery] int year, [FromQuery] int month) =>
        Ok(ApiResponse<List<CashflowEventResponseDto>>.Ok(await events.GetEventsAsync(UserId, year, month)));

    [HttpPost("events")]
    [ProducesResponseType(typeof(ApiResponse<CashflowEventResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateEvent([FromBody] CashflowEventRequestDto request) =>
        Ok(ApiResponse<CashflowEventResponseDto>.Ok(await events.CreateEventAsync(UserId, request)));

    [HttpPut("events/{id}")]
    [ProducesResponseType(typeof(ApiResponse<CashflowEventResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateEvent([FromRoute] Guid id, [FromBody] CashflowEventRequestDto request) =>
        Ok(ApiResponse<CashflowEventResponseDto>.Ok(await events.UpdateEventAsync(UserId, id, request)));

    [HttpDelete("events/{id}")]
    public async Task<IActionResult> DeleteEvent([FromRoute] Guid id) =>
        await events.DeleteEventAsync(UserId, id)
            ? NoContent()
            : NotFound(ApiResponse<object>.Fail("Evento no encontrado."));

    // Books the event as a journal entry; deleting that entry makes it pending again.
    [HttpPost("events/{id}/confirm")]
    [ProducesResponseType(typeof(ApiResponse<CashflowEventResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ConfirmEvent([FromRoute] Guid id, [FromBody] ConfirmCashflowEventRequestDto? request) =>
        Ok(ApiResponse<CashflowEventResponseDto>.Ok(await events.ConfirmEventAsync(UserId, id, request ?? new ConfirmCashflowEventRequestDto())));

    [HttpPost("events/replicate-previous")]
    [ProducesResponseType(typeof(ApiResponse<List<CashflowEventResponseDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ReplicateEvents([FromQuery] int year, [FromQuery] int month) =>
        Ok(ApiResponse<List<CashflowEventResponseDto>>.Ok(await events.ReplicatePreviousMonthAsync(UserId, year, month)));
}
