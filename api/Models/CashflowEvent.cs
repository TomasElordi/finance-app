namespace api.Models;
using System.ComponentModel.DataAnnotations;
using api.Models.Enums;

// A one-off cash movement the budget doesn't cover (salary, a loan payment, a debtor paying
// back), projected on its date until it's confirmed into a journal entry.
public class CashflowEvent
{
    [Key]
    public required Guid Id { get; set; }
    public required Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public required DateOnly Date { get; set; }
    public required string Title { get; set; }
    // Always positive; Type says which way it goes.
    public required decimal Amount { get; set; }
    public required CashflowEventType Type { get; set; }
    // The cash account the money goes into or out of (an account of a cash rubro).
    public required Guid AccountId { get; set; }
    public Account Account { get; set; } = null!;
    // The other side of the entry it becomes: income, an expense, a receivable... Required to
    // confirm it. An outflow to a budgeted expense account counts against that budget.
    public Guid? CounterpartAccountId { get; set; }
    public Account? CounterpartAccount { get; set; }
    // Copied to the next month by "replicate", and assumed there while that month has no events.
    public bool Repeats { get; set; }
    // The entry it was confirmed into. Deleting the entry makes the event pending again.
    public Guid? EntryId { get; set; }
    public Entry? Entry { get; set; }
}
