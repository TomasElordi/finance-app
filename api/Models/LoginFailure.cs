namespace api.Models;
using System.ComponentModel.DataAnnotations;

// A failed login attempt, kept for a short window to throttle password guessing.
// Stored in the database because Lambda instances don't share memory.
public class LoginFailure
{
    [Key]
    public required Guid Id { get; set; }
    // Trimmed and lowercased, so changing the case doesn't get around the limit.
    public required string Email { get; set; }
    // Where the attempt came from (ClientAddress), so failures from one address lock that
    // address out of the account without locking out its owner elsewhere.
    public string? Address { get; set; }
    public required DateTime CreatedAt { get; set; }
}
