namespace api.Models;

// Requests counted for one key (limit + client address, or limit + user) in one fixed
// window. Kept in the database because Lambda instances don't share memory: a limit
// counted in memory is per instance and can be multiplied by starting more of them.
public class RateLimitCounter
{
    public required string Key { get; set; }
    public required DateTime WindowStart { get; set; }
    public int Count { get; set; }
}
