namespace api.Models;
using System.ComponentModel.DataAnnotations;

// Monthly budget of one expense rubro. What it covers is the spending of all its accounts.
public class Budget
{
    [Key]
    public required Guid Id { get; set; }
    public required Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public required Guid GroupId { get; set; }
    public AccountGroup Group { get; set; } = null!;
    public required int Year { get; set; }
    public required int Month { get; set; }
    public required decimal Amount { get; set; }
}
