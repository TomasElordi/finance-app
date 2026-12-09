using api.DTOs;

namespace api.Services;

public interface ICashflowService
{
    Task<CashflowDto> GetAsync(Guid userId, int year, int month);
    Task<decimal?> SetCushionAsync(Guid userId, decimal? cushion);
}
