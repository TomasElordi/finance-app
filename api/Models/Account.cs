namespace api.Models;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using api.Models.Enums;

public class Account
{
    [Key]
    public required Guid Id { get; set; }
    public required Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public required string Name { get; set; }
    public required NatureType Nature { get; set;}
    // Every account belongs to a rubro of its own nature.
    public required Guid GroupId { get; set; }
    public AccountGroup Group { get; set; } = null!;
    // Out of the selectors and frozen: it takes no entries or card purchases until it's
    // unarchived. Only an account with a zero balance and no running card purchase can be archived.
    public bool Archived { get; set; }
    // Expense accounts only: the day of the month its budget is usually paid (rent on the 1st,
    // utilities on the 10th). Null spreads the budget over the month in the cash flow.
    public int? ExpectedDay { get; set; }
    [ConcurrencyCheck]
    public decimal Balance { get; set; } = 0m;
};

