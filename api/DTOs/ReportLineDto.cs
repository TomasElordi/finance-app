namespace api.DTOs;

public class ReportLineDto
{
    public required Guid AccountId { get; set; }
    public required string AccountName { get; set; }
    public required decimal Amount { get; set; }
}

// A rubro in a report: the total of its accounts, and each account.
public class ReportGroupLineDto
{
    public required Guid GroupId { get; set; }
    public required string GroupName { get; set; }
    public required decimal Amount { get; set; }
    public required List<ReportLineDto> Accounts { get; set; }
}
