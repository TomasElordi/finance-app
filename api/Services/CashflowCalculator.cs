using api.DTOs;

namespace api.Services;

// A journal entry's net effect on the cash accounts that day (positive comes in).
internal sealed record CashMovement(DateOnly Date, string Title, decimal Amount);

// A budgeted expense account in a month: its budget, what it already spent and the day it's
// usually paid (null spreads it over the month).
internal sealed record BudgetPlan(Guid AccountId, string AccountName, decimal Budgeted, decimal Spent, int? ExpectedDay);

// A card's statement for a month: due on DueDay, unless it was already paid.
// ByAccount: the user's own items of the statement per expense account (credits subtract).
internal sealed record CardPlan(string CardName, int DueDay, decimal Amount, bool PaidManually, Guid CardId = default, bool PaidByLiability = false,
    IReadOnlyDictionary<Guid, decimal>? ByAccount = null, Guid? EntryId = null)
{
    public bool Paid => PaidManually || PaidByLiability;
}

// A pending event. SignedAmount is positive for an inflow.
internal sealed record EventPlan(Guid? EventId, DateOnly Date, string Title, decimal SignedAmount, Guid? CounterpartAccountId, bool Assumed = false);

// What a month contributes to the projection. AssumedBudgets: its budgets were taken from
// the current month because it has none yet.
internal sealed record MonthPlan(
    int Year,
    int Month,
    IReadOnlyList<BudgetPlan> Budgets,
    IReadOnlyList<CardPlan> Cards,
    IReadOnlyList<EventPlan> Events,
    bool AssumedBudgets = false);

internal sealed record CashflowInput(
    DateOnly From,
    DateOnly To,
    DateOnly Today,
    decimal Opening,
    IReadOnlyList<CashMovement> Movements,
    IReadOnlyList<MonthPlan> Months);

internal sealed record CashflowSummary(
    decimal CurrentBalance,
    decimal FloorBalance,
    DateOnly FloorDate,
    decimal MonthEndBalance,
    CashflowStatus Status);

// The cash flow arithmetic, without a database. Days up to today carry only journal entries;
// later days add what's expected: card statements on their due day, what's left of each
// budget (on its expected day, or spread over the rest of the month) and pending events.
internal static class CashflowCalculator
{
    public const string VariableBudgetTitle = "Gasto variable estimado";

    public static List<CashflowDayDto> Calculate(CashflowInput input)
    {
        if (input.To < input.From)
            throw new ArgumentException("To can't be before From.");

        var byDay = new Dictionary<DateOnly, List<CashflowMovementDto>>();
        void Add(DateOnly date, CashflowMovementDto movement)
        {
            if (date < input.From || date > input.To || movement.Amount == 0m)
                return;
            if (!byDay.TryGetValue(date, out var list))
                byDay[date] = list = [];
            list.Add(movement);
        }

        foreach (var movement in input.Movements)
            Add(movement.Date, new CashflowMovementDto { Kind = CashflowMovementKind.Entry, Title = movement.Title, Amount = movement.Amount });

        foreach (var month in input.Months)
            foreach (var (date, movement) in Project(month, input.Today))
                Add(date, movement);

        var days = new List<CashflowDayDto>();
        var balance = input.Opening;
        for (var date = input.From; date <= input.To; date = date.AddDays(1))
        {
            var movements = byDay.GetValueOrDefault(date) ?? [];
            var opening = balance;
            balance += movements.Sum(m => m.Amount);
            days.Add(new CashflowDayDto
            {
                Date = date,
                Projected = date > input.Today,
                Opening = opening,
                Movements = movements,
                Closing = balance
            });
        }
        return days;
    }

    // The expected movements of one month, from the day after today on.
    internal static IEnumerable<(DateOnly Date, CashflowMovementDto Movement)> Project(MonthPlan month, DateOnly today)
    {
        var daysInMonth = DateTime.DaysInMonth(month.Year, month.Month);
        var monthStart = new DateOnly(month.Year, month.Month, 1);
        var monthEnd = new DateOnly(month.Year, month.Month, daysInMonth);
        var tomorrow = today.AddDays(1);
        if (monthEnd < tomorrow)
            yield break;
        var firstProjected = monthStart > tomorrow ? monthStart : tomorrow;
        DateOnly Day(int day) => new(month.Year, month.Month, Math.Min(day, daysInMonth));

        // Pending events. One whose date already went by still has to happen: it moves to tomorrow.
        // An outflow to a budgeted account fixes when part of that budget is spent, so it counts
        // against the budget instead of on top of it.
        var budgetIds = month.Budgets.Select(b => b.AccountId).ToHashSet();
        var committedByEvents = new Dictionary<Guid, decimal>();
        foreach (var e in month.Events)
        {
            if (e.SignedAmount < 0m && e.CounterpartAccountId is { } counterpart && budgetIds.Contains(counterpart))
                committedByEvents[counterpart] = committedByEvents.GetValueOrDefault(counterpart) - e.SignedAmount;

            var overdue = e.Date < tomorrow;
            yield return (overdue ? tomorrow : e.Date, new CashflowMovementDto
            {
                Kind = CashflowMovementKind.Event,
                Title = e.Title,
                Amount = e.SignedAmount,
                EventId = e.EventId,
                Overdue = overdue,
                Assumed = e.Assumed
            });
        }

        // Card statements still to pay. One due today or earlier and not marked as paid is
        // assumed paid: the projection only covers what hasn't happened yet.
        // Its items go out of cash with the statement, so like events they count against their
        // account's budget instead of on top of it. A paid statement's items don't: by then the
        // payment is booked and already counts as spent.
        var committedByCards = new Dictionary<Guid, decimal>();
        foreach (var card in month.Cards)
        {
            var due = Day(card.DueDay);
            if (card.Paid || due <= today)
                continue;
            foreach (var (accountId, amount) in card.ByAccount ?? new Dictionary<Guid, decimal>())
                committedByCards[accountId] = committedByCards.GetValueOrDefault(accountId) + amount;
            if (card.Amount <= 0m)
                continue;
            yield return (due, new CashflowMovementDto
            {
                Kind = CashflowMovementKind.Card,
                Title = $"Vencimiento {card.CardName}",
                Amount = -card.Amount
            });
        }

        decimal variableRemaining = 0m;
        foreach (var budget in month.Budgets)
        {
            var committed = budget.Spent + committedByEvents.GetValueOrDefault(budget.AccountId) +
                            committedByCards.GetValueOrDefault(budget.AccountId);
            var remaining = Math.Max(0m, budget.Budgeted - committed);
            if (budget.ExpectedDay is not { } expectedDay)
            {
                variableRemaining += remaining;
                continue;
            }

            var date = Day(expectedDay);
            if (date > today)
            {
                yield return (date, FixedBudget(budget, -remaining, false, month.AssumedBudgets));
            }
            // Its day went by. Nothing spent yet means it hasn't been paid: expect it tomorrow.
            // Something spent means it was paid, maybe for less than budgeted.
            else if (committed == 0m)
            {
                yield return (tomorrow, FixedBudget(budget, -remaining, true, month.AssumedBudgets));
            }
        }

        // Spread evenly over the days left, so the parts add up to the exact total.
        var daysLeft = monthEnd.DayNumber - firstProjected.DayNumber + 1;
        decimal previous = 0m;
        for (var i = 1; i <= daysLeft && variableRemaining > 0m; i++)
        {
            var cumulative = decimal.Round(variableRemaining * i / daysLeft, 2);
            yield return (firstProjected.AddDays(i - 1), new CashflowMovementDto
            {
                Kind = CashflowMovementKind.VariableBudget,
                Title = VariableBudgetTitle,
                Amount = -(cumulative - previous),
                Assumed = month.AssumedBudgets
            });
            previous = cumulative;
        }
    }

    private static CashflowMovementDto FixedBudget(BudgetPlan budget, decimal amount, bool overdue, bool assumed) => new()
    {
        Kind = CashflowMovementKind.FixedBudget,
        Title = budget.AccountName,
        Amount = amount,
        Overdue = overdue,
        Assumed = assumed
    };

    // Current balance: end of today, or of the last day if today is past the range, or the
    // opening of the first day if the range is all ahead (next month). Floor: the lowest
    // end-of-day balance from today on (the whole range, if it's all in the past or all ahead).
    public static CashflowSummary Summarize(List<CashflowDayDto> days, DateOnly today, DateOnly monthEnd, decimal? cushion)
    {
        var current = days.LastOrDefault(d => d.Date <= today);
        var ahead = current is null || today > days[^1].Date ? days : days.Where(d => d.Date >= current.Date).ToList();
        var floor = ahead.MinBy(d => d.Closing)!;
        var monthEndDay = days.Last(d => d.Date <= monthEnd);

        var status = floor.Closing < 0m
            ? CashflowStatus.Danger
            : cushion is { } c && floor.Closing < c ? CashflowStatus.Warning : CashflowStatus.Ok;

        return new CashflowSummary(current?.Closing ?? days[0].Opening, floor.Closing, floor.Date, monthEndDay.Closing, status);
    }
}
