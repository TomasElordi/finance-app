namespace api.Models;
using System.ComponentModel.DataAnnotations;

// A credit card. Its statement for month M (the card items active in M) is paid on DueDay of
// M from PaymentAccount, an account of a cash rubro.
public class CreditCard
{
    [Key]
    public required Guid Id { get; set; }
    public required Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public required string Name { get; set; }
    // 1-31; a day past the end of a short month means its last day.
    public required int ClosingDay { get; set; }
    public required int DueDay { get; set; }
    public required Guid PaymentAccountId { get; set; }
    public Account PaymentAccount { get; set; } = null!;
    // Optional Liability account the card's purchases are booked against. When set, a debit to
    // it in a month means that month's statement was paid.
    public Guid? LiabilityAccountId { get; set; }
    public Account? LiabilityAccount { get; set; }
}
