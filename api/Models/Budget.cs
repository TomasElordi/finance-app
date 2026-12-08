namespace api.Models;
using System.ComponentModel.DataAnnotations;

// Monthly budget of one expense account. A rubro has no budget of its own: entries only go to
// accounts, so a rubro's budget is the sum of its accounts' budgets, by their current rubro.
public class Budget
{
    [Key]
    public required Guid Id { get; set; }
    public required Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public required Guid AccountId { get; set; }
    public Account Account { get; set; } = null!;
    public required int Year { get; set; }
    public required int Month { get; set; }
    public required decimal Amount { get; set; }
}
