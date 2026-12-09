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

// A card's statement for a month, as the card section shows it to pay it.
public class CardStatementPaymentDto
{
    public required Guid CardId { get; set; }
    public required string CardName { get; set; }
    public required int Year { get; set; }
    public required int Month { get; set; }
    public required DateOnly DueDate { get; set; }
    // Expenses and taxes minus credits, of every item (the user's and other people's).
    public required decimal Total { get; set; }
    public required Guid PaymentAccountId { get; set; }
    public required string PaymentAccountName { get; set; }
    public Guid? LiabilityAccountId { get; set; }
    // Marked paid by hand, registered with an entry, or paid against the liability account.
    public required bool Paid { get; set; }
    public required bool PaidByLiability { get; set; }
    // The entry the payment was registered with, if it was.
    public Guid? EntryId { get; set; }
    // What the payment entry debits: the user's own items per expense account (negative when
    // credits exceed expenses there).
    public required List<CardStatementPaymentLineDto> Lines { get; set; }
    // Items without an account or of other people: they go to the account picked when paying.
    public required decimal Unassigned { get; set; }
}

public class CardStatementPaymentLineDto
{
    public required Guid AccountId { get; set; }
    public required string AccountName { get; set; }
    public required decimal Amount { get; set; }
}

public class RegisterCardPaymentRequestDto
{
    // Defaults to the statement's due date.
    public DateOnly? Date { get; set; }
    // Defaults to the card's payment account.
    public Guid? PaymentAccountId { get; set; }
    // Where items without an account or of other people go. Defaults to the card's liability
    // account; required when there are such items and the card has none.
    public Guid? UnassignedAccountId { get; set; }
}
