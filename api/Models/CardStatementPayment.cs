namespace api.Models;
using System.ComponentModel.DataAnnotations;

// The user marked a card's statement for a month as paid, so the cash flow stops projecting it.
// Needed when the payment isn't booked against the card's liability account. When the payment
// was registered from the card section it points to the entry it created.
public class CardStatementPayment
{
    [Key]
    public required Guid Id { get; set; }
    public required Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public required Guid CardId { get; set; }
    public CreditCard Card { get; set; } = null!;
    public required int Year { get; set; }
    public required int Month { get; set; }
    public required DateTime CreatedAt { get; set; }
    public Guid? EntryId { get; set; }
    public Entry? Entry { get; set; }
}
