using api.Infrastructure;
using System.ComponentModel;
using api.DTOs;
using api.Models.Enums;
using api.Services;
using ModelContextProtocol.Server;
using static api.Mcp.McpErrors;

namespace api.Mcp;

// Cash flow (flujo de caja): day-by-day balance of the cash accounts, the one-off events that
// feed it, the credit cards' due dates and the settings it depends on.
[McpServerToolType]
public class CashflowTools(
    ICashflowService cashflow,
    ICashflowEventService events,
    ICreditCardService cards,
    IAccountService accounts,
    IHttpContextAccessor httpContextAccessor,
    TimeProvider clock)
{
    private Guid CurrentUserId =>
        httpContextAccessor.HttpContext?.User.GetUserId() ?? throw new UnauthorizedAccessException();

    [McpServerTool(Name = "get_cashflow", ReadOnly = true)]
    [Description("""
        Cash flow (flujo de caja) of a month: the end-of-day balance of the cash accounts (the rubros marked as Disponibilidades), real up to today and projected after. For the current month the projection runs 35 days past today, into next month. It returns the current balance, the lowest projected balance (floor) and its date, the balance at month end, a status (Ok, Warning below the user's cushion, Danger below 0), every day with its movements, and warnings about missing setup.
        Projected movements: credit card statements on their due day, what's left of each budget (on the account's expected day, or spread over the rest of the month), and pending cash flow events. Card items and outflow events with a budgeted expense account count against that budget instead of on top of it (once a statement is paid, its items already count as spent). Next month can be requested too: it's all projected, starting from the balance projected for the end of the current month, and its current balance is that opening balance. Months after next can't be requested.
        """)]
    public Task<object> GetCashflow(
        [Description("Year, e.g. 2026. Defaults to the current year.")] int? year = null,
        [Description("Month 1-12. Defaults to the current month.")] int? month = null)
    {
        var (y, m) = Period(year, month);
        return Run(async () => (object)await cashflow.GetAsync(CurrentUserId, y, m));
    }

    [McpServerTool(Name = "set_cash_cushion", Idempotent = true)]
    [Description("Sets the minimum cash the user wants to keep (colchón). The cash flow warns when the projected balance goes below it. Send null to remove it.")]
    public Task<object> SetCashCushion([Description("Amount, zero or positive; null removes it")] decimal? cushion)
        => Run(async () => (object)new { CashCushion = await cashflow.SetCushionAsync(CurrentUserId, cushion) });

    [McpServerTool(Name = "set_rubro_is_cash", Idempotent = true)]
    [Description("Marks an Asset rubro (account group) as cash (Disponibilidades: wallets, cash, bank accounts used day to day) or unmarks it. The cash flow follows the accounts of the rubros marked as cash. Get the rubro id from list_account_groups.")]
    public Task<object> SetRubroIsCash(
        [Description("Rubro id from list_account_groups")] Guid groupId,
        [Description("True to mark it as cash, false to unmark it")] bool isCash = true)
        => Run(async () => (object)await accounts.SetGroupIsCashAsync(CurrentUserId, groupId, isCash));

    [McpServerTool(Name = "set_account_expected_day", Idempotent = true)]
    [Description("Sets the day of the month an expense account's budget is usually paid (rent on the 1st, utilities on the 10th), for the cash flow. Null spreads its budget over the month instead (groceries, transport).")]
    public Task<object> SetAccountExpectedDay(
        [Description("Expense account id from list_accounts")] Guid accountId,
        [Description("Day 1-31, or null. A day past the end of a short month means its last day.")] int? expectedDay)
        => Run(async () => (object)await accounts.SetExpectedDayAsync(CurrentUserId, accountId, expectedDay));

    // ---- Events ----

    [McpServerTool(Name = "list_cashflow_events", ReadOnly = true)]
    [Description("Lists the cash flow events (one-off inflows or outflows: salary, bonus, a loan payment, a debtor paying back) of a month, with whether each is confirmed (booked as a journal entry) or still pending.")]
    public Task<object> ListCashflowEvents(
        [Description("Year, e.g. 2026. Defaults to the current year.")] int? year = null,
        [Description("Month 1-12. Defaults to the current month.")] int? month = null)
    {
        var (y, m) = Period(year, month);
        return Run(async () => (object)await events.GetEventsAsync(CurrentUserId, y, m));
    }

    [McpServerTool(Name = "create_cashflow_event")]
    [Description("""
        Schedules a cash flow event: money expected to come in (Inflow) or go out (Outflow) of a cash account on a date, that the budget doesn't cover. Salary and other income go here too.
        accountId is a cash account (from a rubro marked as Disponibilidades). counterpartAccountId is optional until it's confirmed: the income, expense, receivable or debt on the other side; it can't be a cash account. An outflow to a budgeted expense account counts against that account's budget instead of on top of it.
        repeats = true copies it to next month with replicate_cashflow_events, and the projection assumes it next month while that month has no events.
        """)]
    public Task<object> CreateCashflowEvent(
        [Description("Date, e.g. 2026-12-20")] DateOnly date,
        [Description("Short title, e.g. \"Sueldo\" or \"Devolución Francisca\"")] string title,
        [Description("Amount, positive, up to 2 decimals")] decimal amount,
        [Description("'Inflow' or 'Outflow'")] CashflowEventType type,
        [Description("Cash account id from list_accounts")] Guid accountId,
        [Description("Optional counterpart account id from list_accounts")] Guid? counterpartAccountId = null,
        [Description("True if it happens every month, like the salary")] bool repeats = false)
        => Run(async () => (object)await events.CreateEventAsync(CurrentUserId, new CashflowEventRequestDto
        {
            Date = date,
            Title = title,
            Amount = amount,
            Type = type,
            AccountId = accountId,
            CounterpartAccountId = counterpartAccountId,
            Repeats = repeats
        }));

    [McpServerTool(Name = "update_cashflow_event", Idempotent = true)]
    [Description("Edits a pending cash flow event. Every field replaces the current value, so read it with list_cashflow_events first and send back the ones that don't change. A confirmed event can't be edited: edit its journal entry instead.")]
    public Task<object> UpdateCashflowEvent(
        [Description("Event id from list_cashflow_events")] Guid eventId,
        [Description("Date, e.g. 2026-12-20")] DateOnly date,
        [Description("Short title")] string title,
        [Description("Amount, positive, up to 2 decimals")] decimal amount,
        [Description("'Inflow' or 'Outflow'")] CashflowEventType type,
        [Description("Cash account id from list_accounts")] Guid accountId,
        [Description("Optional counterpart account id from list_accounts")] Guid? counterpartAccountId = null,
        [Description("True if it happens every month")] bool repeats = false)
        => Run(async () => (object)await events.UpdateEventAsync(CurrentUserId, eventId, new CashflowEventRequestDto
        {
            Date = date,
            Title = title,
            Amount = amount,
            Type = type,
            AccountId = accountId,
            CounterpartAccountId = counterpartAccountId,
            Repeats = repeats
        }));

    [McpServerTool(Name = "confirm_cashflow_event")]
    [Description("Confirms a pending cash flow event once the money actually moved: books it as a journal entry between its cash account and the counterpart, and stops projecting it. Deleting that entry later makes the event pending again. Confirm with the user before running it.")]
    public Task<object> ConfirmCashflowEvent(
        [Description("Event id from list_cashflow_events")] Guid eventId,
        [Description("Date of the entry; defaults to the event's date")] DateOnly? date = null,
        [Description("Counterpart account id; required if the event has none")] Guid? counterpartAccountId = null)
        => Run(async () => (object)await events.ConfirmEventAsync(CurrentUserId, eventId, new ConfirmCashflowEventRequestDto
        {
            Date = date,
            CounterpartAccountId = counterpartAccountId
        }));

    [McpServerTool(Name = "replicate_cashflow_events")]
    [Description("Copies the previous month's repeating cash flow events into year/month, on the same day. Events whose title is already in that month are skipped.")]
    public Task<object> ReplicateCashflowEvents(
        [Description("Target year, e.g. 2026")] int year,
        [Description("Target month 1-12")] int month)
        => Run(async () => (object)await events.ReplicatePreviousMonthAsync(CurrentUserId, year, month));

    [McpServerTool(Name = "delete_cashflow_event", Destructive = true)]
    [Description("Deletes a cash flow event. A confirmed event's journal entry stays. Confirm with the user before deleting.")]
    public Task<object> DeleteCashflowEvent([Description("Event id from list_cashflow_events")] Guid eventId)
        => Run(async () => await events.DeleteEventAsync(CurrentUserId, eventId)
            ? (object)"Event deleted."
            : "Not found: event not found.");

    // ---- Credit cards ----

    [McpServerTool(Name = "list_credit_cards", ReadOnly = true)]
    [Description("Lists the user's credit cards: name, closing day, due day, the cash account the statement is paid from and the optional liability account its purchases are booked against.")]
    public Task<object> ListCreditCards() => Run(async () => (object)await cards.GetCardsAsync(CurrentUserId));

    [McpServerTool(Name = "create_credit_card")]
    [Description("""
        Adds a credit card. Its statement for each month (the card items of that month) is projected as paid on dueDay from paymentAccountId, a cash account.
        liabilityAccountId is optional: the Liability account the card's purchases are booked against; when set, a debit to it during a month marks that month's statement as paid.
        The first card the user creates takes every card item loaded before.
        """)]
    public Task<object> CreateCreditCard(
        [Description("Name, e.g. \"Visa BBVA\"")] string name,
        [Description("Closing day 1-31")] int closingDay,
        [Description("Due day 1-31")] int dueDay,
        [Description("Cash account id the statement is paid from")] Guid paymentAccountId,
        [Description("Optional Liability account id")] Guid? liabilityAccountId = null)
        => Run(async () => (object)await cards.CreateCardAsync(CurrentUserId, new CreditCardRequestDto
        {
            Name = name,
            ClosingDay = closingDay,
            DueDay = dueDay,
            PaymentAccountId = paymentAccountId,
            LiabilityAccountId = liabilityAccountId
        }));

    [McpServerTool(Name = "update_credit_card", Idempotent = true)]
    [Description("Edits a credit card. Every field replaces the current value: read it with list_credit_cards first.")]
    public Task<object> UpdateCreditCard(
        [Description("Card id from list_credit_cards")] Guid cardId,
        [Description("Name")] string name,
        [Description("Closing day 1-31")] int closingDay,
        [Description("Due day 1-31")] int dueDay,
        [Description("Cash account id the statement is paid from")] Guid paymentAccountId,
        [Description("Optional Liability account id")] Guid? liabilityAccountId = null)
        => Run(async () => (object)await cards.UpdateCardAsync(CurrentUserId, cardId, new CreditCardRequestDto
        {
            Name = name,
            ClosingDay = closingDay,
            DueDay = dueDay,
            PaymentAccountId = paymentAccountId,
            LiabilityAccountId = liabilityAccountId
        }));

    [McpServerTool(Name = "set_card_statement_paid", Idempotent = true)]
    [Description("Marks a credit card's statement for a month as paid (or unmarks it), so the cash flow stops projecting its payment. Use it when the user paid the card and the payment isn't booked against the card's liability account; a debit to that account already counts as paid.")]
    public Task<object> SetCardStatementPaid(
        [Description("Card id from list_credit_cards")] Guid cardId,
        [Description("Year of the statement, e.g. 2026")] int year,
        [Description("Month of the statement, 1-12 (the month it's due)")] int month,
        [Description("True if paid, false to unmark it")] bool paid = true)
        => Run(async () => (object)await cards.SetStatementPaidAsync(CurrentUserId, cardId, year, month, paid));

    [McpServerTool(Name = "get_card_statement_payments", ReadOnly = true)]
    [Description("Each credit card's statement for a month and what registering its payment would book: the total, the due date, whether it's paid (and with which entry), the user's items per expense account and the amount of items without an account or of other people.")]
    public Task<object> GetCardStatementPayments(
        [Description("Year of the statement, e.g. 2026")] int year,
        [Description("Month of the statement, 1-12 (the month it's due)")] int month)
        => Run(async () => (object)await cards.GetStatementPaymentsAsync(CurrentUserId, year, month));

    [McpServerTool(Name = "register_card_statement_payment")]
    [Description("Registers the payment of a credit card's statement for a month as a journal entry: the payment account (credit) pays the total, the user's items are debited to their expense accounts and items without an account or of other people to unassignedAccountId (defaults to the card's liability account). The statement then counts as paid; deleting the entry makes it pending again. Check get_card_statement_payments and confirm with the user before registering.")]
    public Task<object> RegisterCardStatementPayment(
        [Description("Card id from list_credit_cards")] Guid cardId,
        [Description("Year of the statement, e.g. 2026")] int year,
        [Description("Month of the statement, 1-12 (the month it's due)")] int month,
        [Description("Date of the payment, yyyy-MM-dd. Defaults to the due date.")] DateOnly? date = null,
        [Description("Cash account it's paid from. Defaults to the card's payment account.")] Guid? paymentAccountId = null,
        [Description("Account for items without an account or of other people. Defaults to the card's liability account.")] Guid? unassignedAccountId = null)
        => Run(async () => (object)await cards.RegisterPaymentAsync(CurrentUserId, cardId, year, month, new RegisterCardPaymentRequestDto
        {
            Date = date,
            PaymentAccountId = paymentAccountId,
            UnassignedAccountId = unassignedAccountId
        }));

    [McpServerTool(Name = "delete_credit_card", Destructive = true)]
    [Description("Deletes a credit card. Its card items stay, without a card, and stop being projected in the cash flow. Confirm with the user before deleting.")]
    public Task<object> DeleteCreditCard([Description("Card id from list_credit_cards")] Guid cardId)
        => Run(async () => await cards.DeleteCardAsync(CurrentUserId, cardId)
            ? (object)"Card deleted."
            : "Not found: card not found.");

    private (int, int) Period(int? year, int? month)
    {
        var (currentYear, currentMonth) = ArgentinaTime.CurrentPeriod(clock);
        return (year ?? currentYear, month ?? currentMonth);
    }
}
