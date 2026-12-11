using api.Infrastructure;
using api.Models.Enums;
using System.Text.Json.Serialization;

namespace api.DTOs;

// Day-by-day balance of the cash accounts (the rubros marked as Disponibilidades): real up to
// today, projected from tomorrow to To. A month before the current one is all real; next month
// is all projected, starting from the balance projected for the end of this one.
public class CashflowDto
{
    public required int Year { get; set; }
    public required int Month { get; set; }
    public required DateOnly Today { get; set; }
    public required DateOnly From { get; set; }
    // The end of the month, or for the current month today + the projection window, so the
    // low point of early next month (card due dates before the salary) shows up.
    public required DateOnly To { get; set; }
    // False when no rubro is marked as cash yet: there's nothing to follow.
    public required bool HasCashAccounts { get; set; }
    public required List<string> CashAccounts { get; set; }
    public decimal? CashCushion { get; set; }
    // Balance at the end of today (or of the month's last day, for a past month, or the
    // projected opening of the 1st, for next month).
    public required decimal CurrentBalance { get; set; }
    // Lowest end-of-day balance from today to To (the whole month, for a past or next month).
    public required decimal FloorBalance { get; set; }
    public required DateOnly FloorDate { get; set; }
    public required decimal MonthEndBalance { get; set; }
    public required CashflowStatus Status { get; set; }
    public required List<CashflowDayDto> Days { get; set; }
    // The card statements due from the month's first day to To (current and next month only), paid or not.
    public required List<CashflowCardStatementDto> CardStatements { get; set; }
    // Things that make the projection incomplete, for the user to fix.
    public required List<string> Warnings { get; set; }
}

[JsonConverter(typeof(StrictEnumConverter<CashflowStatus>))]
public enum CashflowStatus
{
    // The floor stays above the cushion (or above 0 without one).
    Ok,
    // Below the cushion but not below 0.
    Warning,
    // Below 0: an overdraft.
    Danger
}

public class CashflowDayDto
{
    public required DateOnly Date { get; set; }
    public required bool Projected { get; set; }
    public required decimal Opening { get; set; }
    public required List<CashflowMovementDto> Movements { get; set; }
    public required decimal Closing { get; set; }
}

[JsonConverter(typeof(StrictEnumConverter<CashflowMovementKind>))]
public enum CashflowMovementKind
{
    // A journal entry that moves cash (real, or already loaded with a future date).
    Entry,
    // A credit card statement due that day.
    Card,
    // What's left of a budget with an expected day.
    FixedBudget,
    // What's left of the budgets without a day, spread over the rest of the month.
    VariableBudget,
    // A pending cash flow event.
    Event
}

public class CashflowMovementDto
{
    public required CashflowMovementKind Kind { get; set; }
    public required string Title { get; set; }
    // Positive comes in, negative goes out.
    public required decimal Amount { get; set; }
    public Guid? EventId { get; set; }
    // Was due on an earlier day and hasn't happened: moved to tomorrow.
    public bool Overdue { get; set; }
    // Taken from the current month because its own month has no budget or events yet.
    public bool Assumed { get; set; }
}

public class CashflowCardStatementDto
{
    public required Guid CardId { get; set; }
    public required string CardName { get; set; }
    public required int Year { get; set; }
    public required int Month { get; set; }
    public required DateOnly DueDate { get; set; }
    // Expenses and taxes minus credits.
    public required decimal Amount { get; set; }
    // Marked as paid by the user, or a payment booked against the card's liability account.
    public required bool Paid { get; set; }
    // Paid because of a debit to the liability account: unmarking it changes nothing.
    public required bool PaidByLiability { get; set; }
    // The entry the payment was registered with, from the card section.
    public Guid? EntryId { get; set; }
}

public class CashflowSettingsRequestDto
{
    // Null removes the cushion.
    public decimal? CashCushion { get; set; }
}

public class CashflowEventRequestDto
{
    public required DateOnly Date { get; set; }
    public required string Title { get; set; }
    public required decimal Amount { get; set; }
    public required CashflowEventType Type { get; set; }
    // A cash account (from a rubro marked as Disponibilidades).
    public required Guid AccountId { get; set; }
    public Guid? CounterpartAccountId { get; set; }
    public bool Repeats { get; set; }
}

public class CashflowEventResponseDto
{
    public required Guid Id { get; set; }
    public required DateOnly Date { get; set; }
    public required string Title { get; set; }
    public required decimal Amount { get; set; }
    public required CashflowEventType Type { get; set; }
    public required Guid AccountId { get; set; }
    public required string AccountName { get; set; }
    public Guid? CounterpartAccountId { get; set; }
    public string? CounterpartAccountName { get; set; }
    public required bool Repeats { get; set; }
    public required bool Confirmed { get; set; }
    public Guid? EntryId { get; set; }
}

public class ConfirmCashflowEventRequestDto
{
    // Defaults to the event's date.
    public DateOnly? Date { get; set; }
    // Defaults to the event's counterpart; required if it has none.
    public Guid? CounterpartAccountId { get; set; }
}
