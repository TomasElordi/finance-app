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
    public ICollection<Account> Accounts { get; set; } = [];
}
