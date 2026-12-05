namespace api.DTOs;

// One budgeted rubro in a month: what was budgeted, what its accounts spent, and the
// spending of each of them.
public class BudgetSummaryItemDto
{
    public required Guid GroupId { get; set; }
    public required string GroupName { get; set; }
    public required decimal BudgetedAmount { get; set; }
    public required decimal ActualAmount { get; set; }
    public required decimal Percentage { get; set; }
    public required List<ReportLineDto> Accounts { get; set; }
}
