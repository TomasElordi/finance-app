using api.Infrastructure;
using api.Tests.Integration.Infrastructure;

namespace api.Tests.Unit;

public class ArgentinaTimeTests
{
    [Theory]
    // 23:59 in Argentina on the last day of November: still November.
    [InlineData("2026-11-30T23:59:00-03:00", 2026, 11, 30)]
    // 21:00 in Argentina = 00:00 UTC of December 1st: UTC already moved on, Argentina didn't.
    [InlineData("2026-12-01T00:00:00Z", 2026, 11, 30)]
    [InlineData("2026-12-01T02:59:59Z", 2026, 11, 30)]
    // 00:00 in Argentina: December.
    [InlineData("2026-12-01T00:00:00-03:00", 2026, 12, 1)]
    [InlineData("2026-12-01T03:00:00Z", 2026, 12, 1)]
    // New Year's Eve: UTC is in 2027, Argentina still in 2026.
    [InlineData("2027-01-01T02:30:00Z", 2026, 12, 31)]
    [InlineData("2027-01-01T03:00:00Z", 2027, 1, 1)]
    // Midday: both agree.
    [InlineData("2026-06-15T15:00:00Z", 2026, 6, 15)]
    public void Today_UsesArgentinaCalendarDay(string instant, int year, int month, int day)
    {
        var clock = new FixedClock(DateTimeOffset.Parse(instant));

        Assert.Equal(new DateOnly(year, month, day), ArgentinaTime.Today(clock));
        Assert.Equal((year, month), ArgentinaTime.CurrentPeriod(clock));
    }

    [Fact]
    public void DayOf_UtcDateTime_ShiftsThreeHours()
    {
        Assert.Equal(new DateOnly(2026, 11, 30), ArgentinaTime.DayOf(new DateTime(2026, 12, 1, 2, 59, 0, DateTimeKind.Utc)));
        Assert.Equal(new DateOnly(2026, 12, 1), ArgentinaTime.DayOf(new DateTime(2026, 12, 1, 3, 0, 0, DateTimeKind.Utc)));
    }
}
