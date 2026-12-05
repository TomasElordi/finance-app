using api.DTOs;

namespace api.Services;

public interface IReportService
{
    Task<IncomeStatementDto> GetIncomeStatementAsync(Guid userId, int year, int month);
    Task<BalanceSheetDto> GetBalanceSheetAsync(Guid userId, int year);
    Task<List<MonthlyAmountDto>> GetExpenseTrendAsync(Guid userId, int year, int month, int months, Guid? accountId, Guid? groupId = null);
    Task<List<AccountMovementDto>> GetAccountMovementsAsync(Guid userId, Guid? accountId, Guid? groupId, int year, int month);
}
