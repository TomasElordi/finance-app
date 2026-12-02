using api.DTOs;
using api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace api.Controllers;

[Authorize]
[Route("api/card")]
public class CardController(ICardService cardService) : ApiControllerBase
{
    [HttpGet("statement")]
    [ProducesResponseType(typeof(ApiResponse<CardStatementDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetStatement([FromQuery] int year, [FromQuery] int month) =>
        Ok(ApiResponse<CardStatementDto>.Ok(await cardService.GetStatementAsync(UserId, year, month)));

    [HttpGet("upcoming")]
    [ProducesResponseType(typeof(ApiResponse<CardUpcomingDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetUpcoming([FromQuery] int year, [FromQuery] int month) =>
        Ok(ApiResponse<CardUpcomingDto>.Ok(await cardService.GetUpcomingAsync(UserId, year, month)));

    [HttpPost("items")]
    [ProducesResponseType(typeof(ApiResponse<CardItemResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateItem([FromBody] CardItemRequestDto request) =>
        Ok(ApiResponse<CardItemResponseDto>.Ok(await cardService.CreateItemAsync(UserId, request)));

    [HttpPut("items/{id}")]
    [ProducesResponseType(typeof(ApiResponse<CardItemResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateItem([FromRoute] Guid id, [FromBody] CardItemRequestDto request) =>
        Ok(ApiResponse<CardItemResponseDto>.Ok(await cardService.UpdateItemAsync(UserId, id, request)));

    [HttpDelete("items/{id}")]
    // With fromYear/fromMonth, a recurring item stops being charged from that month on
    // instead of being deleted.
    public async Task<IActionResult> DeleteItem([FromRoute] Guid id, [FromQuery] int? fromYear, [FromQuery] int? fromMonth)
    {
        await cardService.DeleteItemAsync(UserId, id, fromYear, fromMonth);
        return NoContent();
    }

    [HttpGet("people")]
    [ProducesResponseType(typeof(ApiResponse<List<PersonDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPeople() =>
        Ok(ApiResponse<List<PersonDto>>.Ok(await cardService.GetPeopleAsync(UserId)));

    [HttpPost("people")]
    [ProducesResponseType(typeof(ApiResponse<PersonDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreatePerson([FromBody] CreatePersonRequestDto request) =>
        Ok(ApiResponse<PersonDto>.Ok(await cardService.CreatePersonAsync(UserId, request)));

    [HttpDelete("people/{id}")]
    public async Task<IActionResult> DeletePerson([FromRoute] Guid id)
    {
        await cardService.DeletePersonAsync(UserId, id);
        return NoContent();
    }
}
