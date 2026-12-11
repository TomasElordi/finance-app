using api.Data;
using api.DTOs;
using api.Exceptions;
using api.Infrastructure;
using api.Models;
using api.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace api.Services;

// Gathers what the cash flow needs from the books (CashflowCalculator does the arithmetic).
public class CashflowService(AppDbContext db, TimeProvider clock) : ICashflowService
{
    // How far past today the current month's projection goes, so the low point of the first
    // days of next month (cards due before the salary comes in) shows up.
    internal const int WindowDays = 35;

    public async Task<CashflowDto> GetAsync(Guid userId, int year, int month)
    {
        Period.Validate(year, month);
        var today = ArgentinaTime.Today(clock);
        var current = today.Year * 12 + today.Month;
        var requested = year * 12 + month;
        if (requested > current + 1)
            throw new ValidationException("El flujo de caja se proyecta hasta el mes que viene: elegí este mes, el siguiente o uno anterior.");

        var from = new DateOnly(year, month, 1);
        var monthEnd = from.AddMonths(1).AddDays(-1);
        var isCurrent = requested == current;
        var isNext = requested == current + 1;
        var to = isCurrent ? today.AddDays(WindowDays) : monthEnd;
        // Next month starts from the balance projected for the end of this one: the projection
        // runs from the 1st of this month, and only next month's days are returned.
        var start = isNext ? from.AddMonths(-1) : from;

        var cushion = await db.Users.Where(u => u.Id == userId).Select(u => u.CashCushion).SingleAsync();
        var cashAccounts = await db.Accounts
            .Where(a => a.UserId == userId && a.Group.IsCash)
            .OrderBy(a => a.Name)
            .Select(a => new { a.Id, a.Name, a.Archived })
            .ToListAsync();
        // Archived accounts still count, for the months they held money (archiving needs a zero
        // balance, so they add nothing today), but they aren't listed.
        var cashIds = cashAccounts.Select(a => a.Id).ToList();
        var warnings = new List<string>();
        if (cashIds.Count == 0)
            warnings.Add("Marcá en Cuentas qué rubros son Disponibilidades (por ejemplo Mercado Pago y Caja) para ver el flujo de caja.");

        var fromUtc = ToUtc(start);
        var opening = await db.EntryLines
            .Where(l => cashIds.Contains(l.AccountId) && l.Entry.UserId == userId && l.Entry.Date < fromUtc)
            .SumAsync(l => l.Type == EntryLineType.Debit ? l.Amount : -l.Amount);

        var toUtc = ToUtc(to.AddDays(1));
        var lines = await db.EntryLines
            .Where(l => cashIds.Contains(l.AccountId) && l.Entry.UserId == userId && l.Entry.Date >= fromUtc && l.Entry.Date < toUtc)
            .Select(l => new { l.EntryId, l.Entry.Date, l.Entry.Title, Amount = l.Type == EntryLineType.Debit ? l.Amount : -l.Amount })
            .ToListAsync();
        // One movement per entry: a transfer between two cash accounts nets to zero.
        var movements = lines
            .GroupBy(l => l.EntryId)
            .Select(g => new CashMovement(DateOnly.FromDateTime(g.First().Date), g.First().Title, g.Sum(l => l.Amount)))
            .Where(m => m.Amount != 0m)
            .ToList();

        var months = new List<MonthPlan>();
        if ((isCurrent || isNext) && cashIds.Count > 0)
        {
            var cards = await db.CreditCards.Where(c => c.UserId == userId).ToListAsync();
            MonthPlan? currentPlan = null;
            for (var m = start; m <= to; m = m.AddMonths(1))
            {
                var plan = await PlanMonthAsync(userId, m.Year, m.Month, cards, currentPlan, warnings);
                currentPlan ??= plan;
                months.Add(plan);
            }
        }

        var days = CashflowCalculator.Calculate(new CashflowInput(start, to, today, opening, movements, months));
        if (isNext)
            days = days.Where(d => d.Date >= from).ToList();
        var summary = CashflowCalculator.Summarize(days, today, monthEnd, cushion);

        return new CashflowDto
        {
            Year = year,
            Month = month,
            Today = today,
            From = from,
            To = to,
            HasCashAccounts = cashIds.Count > 0,
            CashAccounts = cashAccounts.Where(a => !a.Archived).Select(a => a.Name).ToList(),
            CashCushion = cushion,
            CurrentBalance = summary.CurrentBalance,
            FloorBalance = summary.FloorBalance,
            FloorDate = summary.FloorDate,
            MonthEndBalance = summary.MonthEndBalance,
            Status = summary.Status,
            Days = days,
            CardStatements = CardStatements(months, from, to),
            Warnings = warnings.Distinct().ToList()
        };
    }

    // A month's budgets, card statements and pending events. A later month without budgets or
    // events yet takes the current month's (`basis`), marked as assumed.
    private async Task<MonthPlan> PlanMonthAsync(Guid userId, int year, int month, List<CreditCard> cards, MonthPlan? basis, List<string> warnings)
    {
        var start = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc);
        var end = start.AddMonths(1);

        var budgets = await db.Budgets
            .Where(b => b.UserId == userId && b.Year == year && b.Month == month)
            .Select(b => new { b.AccountId, b.Account.Name, b.Amount, b.Account.ExpectedDay })
            .ToListAsync();
        var assumedBudgets = budgets.Count == 0 && basis is not null;
        var budgetSource = assumedBudgets
            ? basis!.Budgets.Select(b => (b.AccountId, Name: b.AccountName, Amount: b.Budgeted, b.ExpectedDay)).ToList()
            : budgets.Select(b => (b.AccountId, b.Name, b.Amount, b.ExpectedDay)).ToList();

        var budgetIds = budgetSource.Select(b => b.AccountId).ToList();
        var spent = await db.EntryLines
            .Where(l => budgetIds.Contains(l.AccountId) && l.Entry.UserId == userId && !l.Entry.IsClosing &&
                        l.Entry.Date >= start && l.Entry.Date < end)
            .GroupBy(l => l.AccountId)
            .Select(g => new { AccountId = g.Key, Total = g.Sum(l => l.Type == EntryLineType.Debit ? l.Amount : -l.Amount) })
            .ToDictionaryAsync(x => x.AccountId, x => x.Total);

        var budgetPlans = budgetSource
            .Select(b => new BudgetPlan(b.AccountId, b.Name, b.Amount, spent.GetValueOrDefault(b.AccountId), b.ExpectedDay))
            .ToList();

        // Each card's statement: expenses and taxes, minus credits.
        var index = CardService.MonthIndex(year, month);
        var statement = await CardService.ActiveIn(db.CardItems, userId, index)
            .GroupBy(i => i.CardId)
            .Select(g => new
            {
                CardId = g.Key,
                Total = g.Sum(i => i.Type == CardItemType.Credit ? -i.Amount : i.Amount)
            })
            .ToListAsync();
        if (statement.Any(s => s.CardId == null && s.Total != 0m))
            warnings.Add(cards.Count == 0
                ? "Tenés gastos de tarjeta pero ninguna tarjeta cargada: cargala con su día de vencimiento para proyectar el pago."
                : "Hay gastos de tarjeta sin tarjeta asignada: no se proyecta su pago.");

        // The user's own items per card and expense account (someone else's share isn't theirs to budget).
        var byAccount = (await CardService.ActiveIn(db.CardItems, userId, index)
                .Where(i => i.CardId != null && i.AccountId != null && i.PersonId == null)
                .GroupBy(i => new { i.CardId, i.AccountId })
                .Select(g => new
                {
                    g.Key.CardId,
                    g.Key.AccountId,
                    Total = g.Sum(i => i.Type == CardItemType.Credit ? -i.Amount : i.Amount)
                })
                .ToListAsync())
            .GroupBy(x => x.CardId!.Value)
            .ToDictionary(g => g.Key, g => (IReadOnlyDictionary<Guid, decimal>)g.ToDictionary(x => x.AccountId!.Value, x => x.Total));

        var liabilityIds = cards.Where(c => c.LiabilityAccountId != null).Select(c => c.LiabilityAccountId!.Value).ToList();
        var paidLiabilities = await db.EntryLines
            .Where(l => liabilityIds.Contains(l.AccountId) && l.Type == EntryLineType.Debit && l.Entry.UserId == userId &&
                        !l.Entry.IsClosing && l.Entry.Date >= start && l.Entry.Date < end)
            .Select(l => l.AccountId)
            .Distinct()
            .ToListAsync();

        var cardIds = cards.Select(c => c.Id).ToList();
        var markedPaid = await db.CardStatementPayments
            .Where(p => p.UserId == userId && cardIds.Contains(p.CardId) && p.Year == year && p.Month == month)
            .ToDictionaryAsync(p => p.CardId, p => p.EntryId);

        var cardPlans = cards
            .Select(c => new CardPlan(
                c.Name,
                c.DueDay,
                statement.Where(s => s.CardId == c.Id).Sum(s => s.Total),
                PaidManually: markedPaid.ContainsKey(c.Id),
                CardId: c.Id,
                PaidByLiability: c.LiabilityAccountId is { } l && paidLiabilities.Contains(l),
                ByAccount: byAccount.GetValueOrDefault(c.Id),
                EntryId: markedPaid.GetValueOrDefault(c.Id)))
            .ToList();

        var startDay = new DateOnly(year, month, 1);
        var endDay = startDay.AddMonths(1);
        var events = await db.CashflowEvents
            .Where(e => e.UserId == userId && e.Date >= startDay && e.Date < endDay)
            .Select(e => new { e.Id, e.Date, e.Title, e.Amount, e.Type, e.CounterpartAccountId, e.EntryId })
            .ToListAsync();
        List<EventPlan> eventPlans;
        if (events.Count == 0 && basis is not null)
        {
            // Nothing loaded for this month yet: the current month's repeating events, same day.
            var basisStart = new DateOnly(basis.Year, basis.Month, 1);
            var basisEnd = basisStart.AddMonths(1);
            var repeating = await db.CashflowEvents
                .Where(e => e.UserId == userId && e.Repeats && e.Date >= basisStart && e.Date < basisEnd)
                .ToListAsync();
            var daysInMonth = DateTime.DaysInMonth(year, month);
            eventPlans = repeating
                .Select(e => new EventPlan(null, new DateOnly(year, month, Math.Min(e.Date.Day, daysInMonth)), e.Title, Signed(e.Type, e.Amount), e.CounterpartAccountId, Assumed: true))
                .ToList();
        }
        else
        {
            eventPlans = events
                .Where(e => e.EntryId == null)
                .Select(e => new EventPlan(e.Id, e.Date, e.Title, Signed(e.Type, e.Amount), e.CounterpartAccountId))
                .ToList();
        }

        return new MonthPlan(year, month, budgetPlans, cardPlans, eventPlans, assumedBudgets);
    }

    private static List<CashflowCardStatementDto> CardStatements(List<MonthPlan> months, DateOnly from, DateOnly to) =>
        months
            .SelectMany(m => m.Cards.Select(c => new CashflowCardStatementDto
            {
                CardId = c.CardId,
                CardName = c.CardName,
                Year = m.Year,
                Month = m.Month,
                DueDate = new DateOnly(m.Year, m.Month, Math.Min(c.DueDay, DateTime.DaysInMonth(m.Year, m.Month))),
                Amount = c.Amount,
                Paid = c.Paid,
                PaidByLiability = c.PaidByLiability,
                EntryId = c.EntryId
            }))
            .Where(s => s.DueDate >= from && s.DueDate <= to && (s.Amount > 0m || s.Paid))
            .OrderBy(s => s.DueDate).ThenBy(s => s.CardName)
            .ToList();

    private static decimal Signed(CashflowEventType type, decimal amount) =>
        type == CashflowEventType.Inflow ? amount : -amount;

    // Entries are calendar dates stored as UTC midnight.
    internal static DateTime ToUtc(DateOnly date) => date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

    public async Task<decimal?> SetCushionAsync(Guid userId, decimal? cushion)
    {
        if (cushion is { } value)
        {
            if (value < 0m)
                throw new ValidationException("El colchón no puede ser negativo.");
            Money.EnsureWithinLimit(value, "El colchón");
            if (decimal.Round(value, 2) != value)
                throw new ValidationException("El colchón no puede tener más de 2 decimales.");
        }
        await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.CashCushion, cushion));
        return cushion;
    }
}
