using api.Data;
using api.Models;
using Microsoft.EntityFrameworkCore;

namespace api.Services;

public interface IRequestThrottle
{
    // Counts one request for the key in the current window and returns the total so far,
    // this one included. Atomic: requests in parallel, on any Lambda instance, each get
    // their own number.
    Task<int> HitAsync(string key, TimeSpan window);

    // The total for the key in the current window, without counting a request.
    Task<int> CountAsync(string key, TimeSpan window);
}

// Fixed-window counters in rate_limit_counters (one row per key and window).
public class RequestThrottle(AppDbContext db) : IRequestThrottle
{
    // Old windows go away as new requests come in; a day covers the longest window in use.
    private static readonly TimeSpan Retention = TimeSpan.FromDays(1);

    public async Task<int> HitAsync(string key, TimeSpan window)
    {
        var start = WindowStart(DateTime.UtcNow, window);
        var cutoff = DateTime.UtcNow - Retention;
        await db.RateLimitCounters.Where(c => c.WindowStart < cutoff).ExecuteDeleteAsync();
        var counts = await db.Database.SqlQuery<int>($"""
            INSERT INTO rate_limit_counters (key, window_start, count) VALUES ({key}, {start}, 1)
            ON CONFLICT (key, window_start) DO UPDATE SET count = rate_limit_counters.count + 1
            RETURNING count AS "Value"
            """).ToListAsync();
        return counts[0];
    }

    public async Task<int> CountAsync(string key, TimeSpan window)
    {
        var start = WindowStart(DateTime.UtcNow, window);
        return await db.RateLimitCounters
            .Where(c => c.Key == key && c.WindowStart == start)
            .Select(c => c.Count)
            .FirstOrDefaultAsync();
    }

    internal static DateTime WindowStart(DateTime now, TimeSpan window) =>
        new(now.Ticks - now.Ticks % window.Ticks, DateTimeKind.Utc);
}
