using api.DTOs;
using api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace api.Controllers;

[Authorize]
[Route("api/card")]
public class CardController(ICardService cardService, ICreditCardService creditCards) : ApiControllerBase
{
    [HttpGet("cards")]
    [ProducesResponseType(typeof(ApiResponse<List<CreditCardResponseDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetCards() =>
        Ok(ApiResponse<List<CreditCardResponseDto>>.Ok(await creditCards.GetCardsAsync(UserId)));

    // The first card takes the items loaded before cards existed.
    [HttpPost("cards")]
    [ProducesResponseType(typeof(ApiResponse<CreditCardResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateCard([FromBody] CreditCardRequestDto request) =>
        Ok(ApiResponse<CreditCardResponseDto>.Ok(await creditCards.CreateCardAsync(UserId, request)));

    [HttpPut("cards/{id}")]
    [ProducesResponseType(typeof(ApiResponse<CreditCardResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateCard([FromRoute] Guid id, [FromBody] CreditCardRequestDto request) =>
        Ok(ApiResponse<CreditCardResponseDto>.Ok(await creditCards.UpdateCardAsync(UserId, id, request)));

    // Its items stay, without a card.
    [HttpDelete("cards/{id}")]
    public async Task<IActionResult> DeleteCard([FromRoute] Guid id) =>
        await creditCards.DeleteCardAsync(UserId, id)
            ? NoContent()
            : NotFound(ApiResponse<object>.Fail("Tarjeta no encontrada."));

    // Marks a month's statement as paid (or not), for the cash flow.
    [HttpPut("cards/{id}/statements/{year:int}/{month:int}/paid")]
    [ProducesResponseType(typeof(ApiResponse<CardStatementPaidResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SetStatementPaid([FromRoute] Guid id, [FromRoute] int year, [FromRoute] int month, [FromBody] CardStatementPaidRequestDto request) =>
        Ok(ApiResponse<CardStatementPaidResponseDto>.Ok(await creditCards.SetStatementPaidAsync(UserId, id, year, month, request.Paid)));

    // Each card's statement for the month, with what paying it would book.
    [HttpGet("statements/{year:int}/{month:int}/payments")]
    [ProducesResponseType(typeof(ApiResponse<List<CardStatementPaymentDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetStatementPayments([FromRoute] int year, [FromRoute] int month) =>
        Ok(ApiResponse<List<CardStatementPaymentDto>>.Ok(await creditCards.GetStatementPaymentsAsync(UserId, year, month)));

    // Books the payment of a month's statement as an entry.
    [HttpPost("cards/{id}/statements/{year:int}/{month:int}/payment")]
    [ProducesResponseType(typeof(ApiResponse<CardStatementPaymentDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RegisterPayment([FromRoute] Guid id, [FromRoute] int year, [FromRoute] int month, [FromBody] RegisterCardPaymentRequestDto request) =>
        Ok(ApiResponse<CardStatementPaymentDto>.Ok(await creditCards.RegisterPaymentAsync(UserId, id, year, month, request)));

    [HttpGet("statement")]
    [ProducesResponseType(typeof(ApiResponse<CardStatementDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetStatement([FromQuery] int year, [FromQuery] int month, [FromQuery] Guid? cardId) =>
        Ok(ApiResponse<CardStatementDto>.Ok(await cardService.GetStatementAsync(UserId, year, month, cardId)));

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
