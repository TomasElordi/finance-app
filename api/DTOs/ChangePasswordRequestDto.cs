using System.ComponentModel.DataAnnotations;

namespace api.DTOs;

public class ChangePasswordRequestDto
{
    [Required]
    [StringLength(100)]
    public required string CurrentPassword { get; set; }

    // Same rules as the password chosen at registration.
    [Required]
    [StringLength(100, MinimumLength = 8)]
    public required string NewPassword { get; set; }
}
