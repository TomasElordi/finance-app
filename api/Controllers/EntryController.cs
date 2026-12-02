using api.DTOs;
using api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace api.Controllers;

[Authorize]
[Route("/api/entry")]
public class EntryController(IEntryService entryService) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<GetEntriesResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get([FromQuery] int page = 1, [FromQuery] int pageSize = 20)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 100);
        return Ok(ApiResponse<GetEntriesResponseDto>.Ok(await entryService.GetEntriesAsync(UserId, page, pageSize)));
    }

    [HttpGet("{id}")]
    [ProducesResponseType(typeof(ApiResponse<EntryResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get([FromRoute] Guid id) =>
        await entryService.GetEntryAsync(UserId, id) is { } entry
            ? Ok(ApiResponse<EntryResponseDto>.Ok(entry))
            : NotFound(ApiResponse<EntryResponseDto>.Fail("Entry not found."));

    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<EntryResponseDto>), StatusCodes.Status201Created)]
    public async Task<IActionResult> Post([FromBody] PostEntryRequestDto dto)
    {
        var entry = await entryService.CreateEntryAsync(UserId, dto);
        return Created($"/api/entry/{entry.Id}", ApiResponse<EntryResponseDto>.Ok(entry));
    }

    [HttpPost("bulk")]
    [ProducesResponseType(typeof(ApiResponse<List<EntryResponseDto>>), StatusCodes.Status201Created)]
    public async Task<IActionResult> PostBulk([FromBody] PostBulkEntryRequestDto dto) =>
        Created("/api/entry", ApiResponse<List<EntryResponseDto>>.Ok(await entryService.CreateEntriesAsync(UserId, dto.Entries)));

    [HttpPost("close-month")]
    [ProducesResponseType(typeof(ApiResponse<EntryResponseDto>), StatusCodes.Status201Created)]
    public async Task<IActionResult> CloseMonth()
    {
        var entry = await entryService.CreateClosingEntryAsync(UserId);
        return Created($"/api/entry/{entry.Id}", ApiResponse<EntryResponseDto>.Ok(entry));
    }

    [HttpPut("{id}")]
    [ProducesResponseType(typeof(ApiResponse<EntryResponseDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Put([FromRoute] Guid id, [FromBody] PutEntryRequestDto dto) =>
        await entryService.UpdateEntryAsync(UserId, id, dto) is { } entry
            ? Ok(ApiResponse<EntryResponseDto>.Ok(entry))
            : NotFound(ApiResponse<EntryResponseDto>.Fail("Entry not found."));

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete([FromRoute] Guid id) =>
        await entryService.DeleteEntryAsync(UserId, id)
            ? NoContent()
            : NotFound(ApiResponse<EntryResponseDto>.Fail("Entry not exists."));
}
