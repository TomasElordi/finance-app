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
    // Every account belongs to a rubro of its own nature. Nullable in the database only
    // until the backfill is enforced (see the AddAccountGroups migration); the services
    // always set it.
    public Guid? GroupId { get; set; }
    public AccountGroup? Group { get; set; }
    [ConcurrencyCheck]
    public decimal Balance { get; set; } = 0m;
};

