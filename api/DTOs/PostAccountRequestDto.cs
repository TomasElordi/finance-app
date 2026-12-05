using System.ComponentModel.DataAnnotations;
using api.Models.Enums;

namespace api.DTOs;

public class PostAccountRequestDto
{
    [Required]
    [StringLength(100, MinimumLength = 1)]
    public required string Name { get; set; }

    [Required]
    public required NatureType Nature { get; set; }

    // The rubro the account goes in. Optional over REST only until the web app sends it:
    // without it the account goes in the rubro of the same name and nature, created if needed.
    public Guid? GroupId { get; set; }
}

public class PutAccountRequestDto
{
    [Required]
    [StringLength(100, MinimumLength = 1)]
    public required string Name { get; set; }

    [Required]
    public required Guid GroupId { get; set; }
}
