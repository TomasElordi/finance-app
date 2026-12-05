namespace api.DTOs;

public class UpsertBudgetRequestDto
{
    // Expense rubro
    public required Guid GroupId { get; set; }
    public required int Year { get; set; }
    public required int Month { get; set; }
    public required decimal Amount { get; set; }
}
