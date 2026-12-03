namespace api.Infrastructure;

// "Today" for the user is the calendar day in Argentina, not in UTC: from 21:00 on the
// last day of a month, UTC is already in the next one. Argentina has no DST, so a fixed
// offset gives its calendar day without relying on the host's time zone database.
// Everything that needs the current day or month takes a TimeProvider, so tests can pin
// the clock.
public static class ArgentinaTime
{
    public static readonly TimeSpan Offset = TimeSpan.FromHours(-3);

    public static DateOnly DayOf(DateTimeOffset instant) => DateOnly.FromDateTime(instant.ToOffset(Offset).DateTime);

    public static DateOnly DayOf(DateTime utc) => DayOf(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)));

    public static DateOnly Today(TimeProvider clock) => DayOf(clock.GetUtcNow());

    public static (int Year, int Month) CurrentPeriod(TimeProvider clock)
    {
        var today = Today(clock);
        return (today.Year, today.Month);
    }
}
