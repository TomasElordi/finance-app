namespace api.DTOs;
using api.Models.Enums;

public class AccountResponseDto
{
    public required Guid Id { get; set; }
    public required string Name { get; set; }
    public required NatureType Nature { get; set; }
    public required decimal Balance { get; set; }
    public required Guid GroupId { get; set; }
    public required string GroupName { get; set; }
    public required bool Archived { get; set; }
    // Expense accounts: the day of the month its budget is usually paid, or null.
    public int? ExpectedDay { get; set; }
}

public class PutExpectedDayRequestDto
{
    // 1-31, or null to spread the budget over the month.
    [System.ComponentModel.DataAnnotations.Range(1, 31)]
    public int? ExpectedDay { get; set; }
}
