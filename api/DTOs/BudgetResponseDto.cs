namespace api.DTOs;

public class BudgetResponseDto
{
    public required Guid Id { get; set; }
    public required Guid GroupId { get; set; }
    public required string GroupName { get; set; }
    public required int Year { get; set; }
    public required int Month { get; set; }
    public required decimal Amount { get; set; }
}
