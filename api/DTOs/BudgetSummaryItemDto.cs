namespace api.DTOs;

// One budgeted rubro in a month: its budget (the sum of its accounts' budgets), what its
// accounts spent, and each account.
public class BudgetSummaryItemDto
{
    public required Guid GroupId { get; set; }
    public required string GroupName { get; set; }
    public required decimal BudgetedAmount { get; set; }
    public required decimal ActualAmount { get; set; }
    public required decimal Percentage { get; set; }
    public required List<BudgetAccountLineDto> Accounts { get; set; }
}

// An account of a budgeted rubro: budgeted ones, and unbudgeted ones that spent in the month.
public class BudgetAccountLineDto
{
    public required Guid AccountId { get; set; }
    public required string AccountName { get; set; }
    // Null when the account has no budget this month: its spending still counts for the rubro.
    public decimal? BudgetedAmount { get; set; }
    public required decimal ActualAmount { get; set; }
    // Null when the account has no budget this month.
    public decimal? Percentage { get; set; }
}
