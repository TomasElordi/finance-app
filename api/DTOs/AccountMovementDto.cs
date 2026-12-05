using api.Models.Enums;

namespace api.DTOs;

public class AccountMovementDto
{
    public required Guid EntryId { get; set; }
    public required string EntryTitle { get; set; }
    public required DateTime Date { get; set; }
    // The account the line went to: the one asked for, or one of the rubro's
    public required Guid AccountId { get; set; }
    public required string AccountName { get; set; }
    public required EntryLineType Type { get; set; }
    public required decimal Amount { get; set; }
}
