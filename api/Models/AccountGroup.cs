namespace api.Models;
using System.ComponentModel.DataAnnotations;
using api.Models.Enums;

// A "rubro": groups accounts of one nature (Alimentos holds Carnicería, Verdulería...).
// It isn't an account: it takes no journal lines and has no balance of its own.
public class AccountGroup
{
    [Key]
    public required Guid Id { get; set; }
    public required Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public required string Name { get; set; }
    public required NatureType Nature { get; set; }
    // Hidden from lists and new budgets; still shown in the months where it had a budget.
    // Only an empty rubro can be archived, and an archived one takes no accounts or budgets.
    public bool Archived { get; set; }
    // Asset rubros only: its accounts are "Disponibilidades" (cash and wallets), the money the
    // cash flow follows day by day.
    public bool IsCash { get; set; }
    public ICollection<Account> Accounts { get; set; } = [];
}
