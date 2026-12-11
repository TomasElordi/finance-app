using api.DTOs;
using api.Services;

namespace api.Tests.Unit;

public class CashflowCalculatorTests
{
    private static readonly DateOnly Today = new(2026, 12, 9);

    private static DateOnly Dec(int day) => new(2026, 12, day);

    private static MonthPlan December(
        IReadOnlyList<BudgetPlan>? budgets = null,
        IReadOnlyList<CardPlan>? cards = null,
        IReadOnlyList<EventPlan>? events = null) =>
        new(2026, 12, budgets ?? [], cards ?? [], events ?? []);

    private static List<CashflowDayDto> Run(
        decimal opening = 1000m,
        IReadOnlyList<CashMovement>? movements = null,
        IReadOnlyList<MonthPlan>? months = null,
        DateOnly? to = null,
        DateOnly? today = null) =>
        CashflowCalculator.Calculate(new CashflowInput(Dec(1), to ?? Dec(31), today ?? Today, opening, movements ?? [], months ?? []));

    private static CashflowDayDto Day(List<CashflowDayDto> days, DateOnly date) => days.Single(d => d.Date == date);

    [Fact]
    public void Calculate_RealMovements_AccumulateDayByDay()
    {
        var days = Run(movements: [new(Dec(3), "Super", -200m), new(Dec(3), "Sueldo", 500m), new(Dec(5), "Luz", -100m)]);

        Assert.Equal(31, days.Count);
        Assert.Equal(1000m, Day(days, Dec(1)).Closing);
        Assert.Equal(1000m, Day(days, Dec(3)).Opening);
        Assert.Equal(1300m, Day(days, Dec(3)).Closing);
        Assert.Equal(2, Day(days, Dec(3)).Movements.Count);
        Assert.Equal(1200m, Day(days, Dec(31)).Closing);
        Assert.False(Day(days, Today).Projected);
        Assert.True(Day(days, Today.AddDays(1)).Projected);
    }

    [Fact]
    public void Calculate_FixedBudgetAhead_GoesOutOnItsDayForWhatsLeft()
    {
        var days = Run(months: [December(budgets: [new(Guid.NewGuid(), "Luz", 400m, 150m, 15)])]);

        var movement = Assert.Single(Day(days, Dec(15)).Movements);
        Assert.Equal(CashflowMovementKind.FixedBudget, movement.Kind);
        Assert.Equal("Luz", movement.Title);
        Assert.Equal(-250m, movement.Amount);
        Assert.Equal(750m, days[^1].Closing);
    }

    [Fact]
    public void Calculate_FixedBudgetAlreadyPaidInFull_ProjectsNothing()
    {
        var days = Run(months: [December(budgets: [new(Guid.NewGuid(), "Alquiler", 400m, 450m, 20)])]);

        Assert.All(days, d => Assert.Empty(d.Movements));
    }

    [Fact]
    public void Calculate_FixedBudgetPastItsDayAndUnpaid_GoesOutTomorrowAsOverdue()
    {
        var days = Run(months: [December(budgets: [new(Guid.NewGuid(), "Alquiler", 400m, 0m, 1)])]);

        var movement = Assert.Single(Day(days, Dec(10)).Movements);
        Assert.True(movement.Overdue);
        Assert.Equal(-400m, movement.Amount);
    }

    [Fact]
    public void Calculate_FixedBudgetPastItsDayAndPartlyPaid_IsTakenAsPaid()
    {
        var days = Run(months: [December(budgets: [new(Guid.NewGuid(), "Luz", 400m, 390m, 5)])]);

        Assert.All(days, d => Assert.Empty(d.Movements));
    }

    [Fact]
    public void Calculate_FixedBudgetDueToday_IsTakenAsAlreadyDue()
    {
        // Today is real: an unpaid item due today moves to tomorrow.
        var days = Run(months: [December(budgets: [new(Guid.NewGuid(), "Gas", 100m, 0m, 9)])]);

        Assert.True(Assert.Single(Day(days, Dec(10)).Movements).Overdue);
    }

    [Fact]
    public void Calculate_ExpectedDayPastMonthEnd_UsesTheLastDay()
    {
        var february = new MonthPlan(2027, 2, [new(Guid.NewGuid(), "Expensas", 300m, 0m, 31)], [], []);

        var days = CashflowCalculator.Calculate(new CashflowInput(new(2027, 2, 1), new(2027, 2, 28), new(2027, 2, 10), 0m, [], [february]));

        Assert.Equal(-300m, Assert.Single(days.Single(d => d.Date == new DateOnly(2027, 2, 28)).Movements).Amount);
    }

    [Fact]
    public void Calculate_VariableBudget_IsSpreadOverTheRestOfTheMonthAndAddsUpExactly()
    {
        // 22 days left (10th to 31st); 1000 / 22 isn't exact.
        var days = Run(opening: 0m, months: [December(budgets:
        [
            new(Guid.NewGuid(), "Super", 800m, 300m, null),
            new(Guid.NewGuid(), "Nafta", 500m, 0m, null),
        ])]);

        var variable = days.SelectMany(d => d.Movements).Where(m => m.Kind == CashflowMovementKind.VariableBudget).ToList();
        Assert.Equal(22, variable.Count);
        Assert.Equal(-1000m, variable.Sum(m => m.Amount));
        Assert.Empty(Day(days, Today).Movements);
        Assert.All(variable, m => Assert.InRange(m.Amount, -45.46m, -45.45m));
        Assert.Equal(-1000m, days[^1].Closing);
    }

    [Fact]
    public void Calculate_VariableBudgetOverspent_DoesntGiveMoneyBack()
    {
        var days = Run(months: [December(budgets: [new(Guid.NewGuid(), "Super", 100m, 500m, null)])]);

        Assert.All(days, d => Assert.Empty(d.Movements));
    }

    [Fact]
    public void Calculate_LastDayOfMonth_HasNoVariableDaysLeft()
    {
        var days = Run(today: Dec(31), months: [December(budgets: [new(Guid.NewGuid(), "Super", 100m, 0m, null)])]);

        Assert.All(days, d => Assert.Empty(d.Movements));
    }

    [Fact]
    public void Calculate_CardDueAhead_GoesOutOnTheDueDay()
    {
        var days = Run(months: [December(cards: [new("Visa", 20, 700m, false)])]);

        var movement = Assert.Single(Day(days, Dec(20)).Movements);
        Assert.Equal(CashflowMovementKind.Card, movement.Kind);
        Assert.Equal("Vencimiento Visa", movement.Title);
        Assert.Equal(-700m, movement.Amount);
    }

    [Theory]
    [InlineData(20, true)]   // paid early
    [InlineData(5, false)]   // due date already went by
    [InlineData(9, false)]   // due today
    public void Calculate_CardPaidOrAlreadyDue_IsNotProjected(int dueDay, bool paid)
    {
        var days = Run(months: [December(cards: [new("Visa", dueDay, 700m, paid)])]);

        Assert.All(days, d => Assert.Empty(d.Movements));
    }

    [Fact]
    public void Calculate_CardWithOnlyCredits_IsNotProjected()
    {
        var days = Run(months: [December(cards: [new("Visa", 20, -50m, false)])]);

        Assert.All(days, d => Assert.Empty(d.Movements));
    }

    [Fact]
    public void Calculate_PendingEvents_GoOnTheirDateWithTheirSign()
    {
        var days = Run(months: [December(events:
        [
            new(Guid.NewGuid(), Dec(18), "Aguinaldo", 900m, null),
            new(Guid.NewGuid(), Dec(22), "Cuota préstamo", -300m, null),
        ])]);

        Assert.Equal(900m, Assert.Single(Day(days, Dec(18)).Movements).Amount);
        Assert.Equal(-300m, Assert.Single(Day(days, Dec(22)).Movements).Amount);
        Assert.Equal(1600m, days[^1].Closing);
    }

    [Fact]
    public void Calculate_PendingEventFromAnEarlierDay_MovesToTomorrowAsOverdue()
    {
        var id = Guid.NewGuid();
        var days = Run(months: [December(events: [new(id, Dec(3), "Devolución Francisca", 200m, null)])]);

        var movement = Assert.Single(Day(days, Dec(10)).Movements);
        Assert.True(movement.Overdue);
        Assert.Equal(id, movement.EventId);
        Assert.Empty(Day(days, Dec(3)).Movements);
    }

    [Fact]
    public void Calculate_OutflowEventToABudgetedAccount_CountsAgainstThatBudget()
    {
        var dentist = Guid.NewGuid();
        var days = Run(opening: 0m, months: [December(
            budgets: [new(dentist, "Salud", 500m, 100m, 25)],
            events: [new(Guid.NewGuid(), Dec(15), "Dentista", -300m, dentist)])]);

        // 300 on the 15th, and only 500 - 100 - 300 = 100 left on the 25th.
        Assert.Equal(-300m, Assert.Single(Day(days, Dec(15)).Movements).Amount);
        Assert.Equal(-100m, Assert.Single(Day(days, Dec(25)).Movements).Amount);
        Assert.Equal(-400m, days[^1].Closing);
    }

    [Fact]
    public void Calculate_OutflowEventCoveringAVariableBudget_LeavesNothingToSpread()
    {
        var groceries = Guid.NewGuid();
        var days = Run(opening: 0m, months: [December(
            budgets: [new(groceries, "Super", 500m, 0m, null)],
            events: [new(Guid.NewGuid(), Dec(15), "Compra grande", -600m, groceries)])]);

        Assert.DoesNotContain(days.SelectMany(d => d.Movements), m => m.Kind == CashflowMovementKind.VariableBudget);
        Assert.Equal(-600m, days[^1].Closing);
    }

    [Fact]
    public void Calculate_PendingCardItemsOfABudgetedAccount_CountAgainstThatBudget()
    {
        var internet = Guid.NewGuid();
        var groceries = Guid.NewGuid();
        var days = Run(opening: 0m, months: [December(
            budgets: [new(internet, "Internet", 300m, 0m, 10), new(groceries, "Super", 1000m, 0m, null)],
            cards: [new("Visa", 20, 1100m, false, ByAccount: new Dictionary<Guid, decimal> { [internet] = 300m, [groceries] = 400m })])]);

        // The card takes 1,100 on the 20th; Internet is covered by it and groceries only have
        // 1,000 - 400 = 600 left to spread: 1,700 in all, not 2,400.
        Assert.DoesNotContain(days.SelectMany(d => d.Movements), m => m.Kind == CashflowMovementKind.FixedBudget);
        Assert.Equal(-1100m, Assert.Single(Day(days, Dec(20)).Movements, m => m.Kind == CashflowMovementKind.Card).Amount);
        Assert.Equal(-600m, days.SelectMany(d => d.Movements).Where(m => m.Kind == CashflowMovementKind.VariableBudget).Sum(m => m.Amount));
        Assert.Equal(-1700m, days[^1].Closing);
    }

    [Theory]
    [InlineData(20, true)]   // marked as paid: the payment is already booked as spent
    [InlineData(5, false)]   // already due: assumed paid
    public void Calculate_PaidCardItems_DontCountAgainstTheBudgetAgain(int dueDay, bool paid)
    {
        var internet = Guid.NewGuid();
        var days = Run(opening: 0m, months: [December(
            budgets: [new(internet, "Internet", 300m, 100m, 15)],
            cards: [new("Visa", dueDay, 100m, paid, ByAccount: new Dictionary<Guid, decimal> { [internet] = 100m })])]);

        Assert.Equal(-200m, Assert.Single(Day(days, Dec(15)).Movements).Amount);
    }

    [Fact]
    public void Calculate_CardCreditsOnABudgetedAccount_GiveBudgetBack()
    {
        var groceries = Guid.NewGuid();
        var days = Run(opening: 0m, months: [December(
            budgets: [new(groceries, "Super", 500m, 0m, 25)],
            cards: [new("Visa", 20, 0m, false, ByAccount: new Dictionary<Guid, decimal> { [groceries] = 0m })])]);

        // A statement that nets to zero projects nothing; the whole budget is still ahead.
        Assert.Equal(-500m, Assert.Single(Day(days, Dec(25)).Movements).Amount);
    }

    [Fact]
    public void Calculate_WindowIntoNextMonth_ProjectsNextMonthFromItsFirstDay()
    {
        var january = new MonthPlan(2027, 1,
            [new(Guid.NewGuid(), "Super", 310m, 0m, null)],
            [new("Visa", 7, 1000m, false)],
            [new(null, new DateOnly(2027, 1, 5), "Sueldo", 2000m, null, Assumed: true)],
            AssumedBudgets: true);

        var days = CashflowCalculator.Calculate(new CashflowInput(Dec(1), new(2027, 1, 13), Today, 0m, [], [December(), january]));

        var jan5 = days.Single(d => d.Date == new DateOnly(2027, 1, 5));
        Assert.Contains(jan5.Movements, m => m.Kind == CashflowMovementKind.Event && m.Assumed && m.Amount == 2000m);
        var jan7 = days.Single(d => d.Date == new DateOnly(2027, 1, 7));
        Assert.Contains(jan7.Movements, m => m.Kind == CashflowMovementKind.Card && m.Amount == -1000m);
        // 310 over January's 31 days, only the 13 inside the window.
        var variable = days.SelectMany(d => d.Movements).Where(m => m.Kind == CashflowMovementKind.VariableBudget).ToList();
        Assert.Equal(13, variable.Count);
        Assert.All(variable, m => Assert.True(m.Assumed));
        Assert.Equal(-130m, variable.Sum(m => m.Amount));
        Assert.Equal(44, days.Count); // December 1st to January 13th
    }

    [Fact]
    public void Calculate_PastMonth_ProjectsNothing()
    {
        var november = new MonthPlan(2026, 11, [new(Guid.NewGuid(), "Super", 100m, 0m, null)], [new("Visa", 20, 50m, false)], []);

        var days = CashflowCalculator.Calculate(new CashflowInput(new(2026, 11, 1), new(2026, 11, 30), Today, 10m, [], [november]));

        Assert.All(days, d => Assert.False(d.Projected));
        Assert.All(days, d => Assert.Empty(d.Movements));
    }

    [Fact]
    public void Calculate_MovementsOutsideTheRange_AreIgnored()
    {
        var days = Run(movements: [new(new DateOnly(2027, 2, 1), "Lejos", -50m)]);

        Assert.Equal(1000m, days[^1].Closing);
    }

    // ---- Summary ----

    private static List<CashflowDayDto> Closings(params decimal[] closings) => closings
        .Select((c, i) => new CashflowDayDto { Date = Dec(i + 1), Projected = Dec(i + 1) > Today, Opening = 0m, Movements = [], Closing = c })
        .ToList();

    [Fact]
    public void Summarize_FindsTheLowestBalanceFromTodayOn()
    {
        // The 2nd is lower, but it's in the past.
        var days = Closings(100, -50, 80, 80, 80, 80, 80, 80, 70, 60, 40, 90);

        var summary = CashflowCalculator.Summarize(days, Today, Dec(12), cushion: null);

        Assert.Equal(70m, summary.CurrentBalance);
        Assert.Equal(40m, summary.FloorBalance);
        Assert.Equal(Dec(11), summary.FloorDate);
        Assert.Equal(90m, summary.MonthEndBalance);
        Assert.Equal(CashflowStatus.Ok, summary.Status);
    }

    [Fact]
    public void Summarize_RangeAllAhead_StartsFromTheFirstDaysOpening()
    {
        // Next month: every day is after today. The first day's own movements count for the floor.
        var days = new List<CashflowDayDto>
        {
            new() { Date = new DateOnly(2027, 1, 1), Projected = true, Opening = 500m, Movements = [], Closing = 300m },
            new() { Date = new DateOnly(2027, 1, 2), Projected = true, Opening = 300m, Movements = [], Closing = 400m }
        };

        var summary = CashflowCalculator.Summarize(days, Today, new DateOnly(2027, 1, 31), cushion: null);

        Assert.Equal(500m, summary.CurrentBalance);
        Assert.Equal(300m, summary.FloorBalance);
        Assert.Equal(new DateOnly(2027, 1, 1), summary.FloorDate);
        Assert.Equal(400m, summary.MonthEndBalance);
    }

    [Fact]
    public void Summarize_MonthEnd_IsTheLastDayOfTheMonthNotOfTheWindow()
    {
        var days = Closings(10, 10, 10, 10, 10, 10, 10, 10, 10, 20, 30);

        var summary = CashflowCalculator.Summarize(days, Today, Dec(10), cushion: null);

        Assert.Equal(20m, summary.MonthEndBalance);
    }

    [Theory]
    [InlineData(-1, null, CashflowStatus.Danger)]
    [InlineData(-1, 100, CashflowStatus.Danger)]
    [InlineData(50, 100, CashflowStatus.Warning)]
    [InlineData(100, 100, CashflowStatus.Ok)]
    [InlineData(0, null, CashflowStatus.Ok)]
    public void Summarize_Status_ComparesTheFloorWithZeroAndTheCushion(int floor, int? cushion, CashflowStatus expected)
    {
        var days = Closings(500, 500, 500, 500, 500, 500, 500, 500, 500, floor);

        Assert.Equal(expected, CashflowCalculator.Summarize(days, Today, Dec(10), cushion).Status);
    }

    [Fact]
    public void Summarize_PastMonth_TakesTheFloorOfTheWholeMonth()
    {
        var days = Closings(100, -20, 50);

        var summary = CashflowCalculator.Summarize(days, Today, Dec(3), cushion: null);

        Assert.Equal(50m, summary.CurrentBalance);
        Assert.Equal(-20m, summary.FloorBalance);
        Assert.Equal(Dec(2), summary.FloorDate);
        Assert.Equal(CashflowStatus.Danger, summary.Status);
    }
}
