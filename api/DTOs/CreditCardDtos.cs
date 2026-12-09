namespace api.DTOs;

public class CreditCardRequestDto
{
    public required string Name { get; set; }
    public required int ClosingDay { get; set; }
    public required int DueDay { get; set; }
    // Account of a cash rubro the statement is paid from.
    public required Guid PaymentAccountId { get; set; }
    // Optional Liability account its purchases are booked against.
    public Guid? LiabilityAccountId { get; set; }
}

public class CardStatementPaidRequestDto
{
    public required bool Paid { get; set; }
}

public class CardStatementPaidResponseDto
{
    public required Guid CardId { get; set; }
    public required int Year { get; set; }
    public required int Month { get; set; }
    public required bool Paid { get; set; }
}

public class CreditCardResponseDto
{
    public required Guid Id { get; set; }
    public required string Name { get; set; }
    public required int ClosingDay { get; set; }
    public required int DueDay { get; set; }
    public required Guid PaymentAccountId { get; set; }
    public required string PaymentAccountName { get; set; }
    public Guid? LiabilityAccountId { get; set; }
    public string? LiabilityAccountName { get; set; }
}
