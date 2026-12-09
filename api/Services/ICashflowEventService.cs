using api.DTOs;

namespace api.Services;

public interface ICashflowEventService
{
    Task<List<CashflowEventResponseDto>> GetEventsAsync(Guid userId, int year, int month);
    Task<CashflowEventResponseDto> CreateEventAsync(Guid userId, CashflowEventRequestDto request);
    Task<CashflowEventResponseDto> UpdateEventAsync(Guid userId, Guid eventId, CashflowEventRequestDto request);
    Task<bool> DeleteEventAsync(Guid userId, Guid eventId);
    Task<CashflowEventResponseDto> ConfirmEventAsync(Guid userId, Guid eventId, ConfirmCashflowEventRequestDto request);
    Task<List<CashflowEventResponseDto>> ReplicatePreviousMonthAsync(Guid userId, int year, int month);
}
