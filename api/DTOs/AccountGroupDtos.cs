using System.ComponentModel.DataAnnotations;
using api.Models.Enums;

namespace api.DTOs;

public class AccountGroupResponseDto
{
    public required Guid Id { get; set; }
    public required string Name { get; set; }
    public required NatureType Nature { get; set; }
    // Sum of its accounts' balances
    public required decimal Balance { get; set; }
    public required int AccountCount { get; set; }
    public required bool Archived { get; set; }
    // Asset rubros: its accounts are cash (Disponibilidades) for the cash flow.
    public required bool IsCash { get; set; }
}

public class GetAccountGroupsResponseDto
{
    public required ICollection<AccountGroupResponseDto> Groups { get; set; }
}

public class PostAccountGroupRequestDto
{
    [Required]
    [StringLength(100, MinimumLength = 1)]
    public required string Name { get; set; }

    [Required]
    public required NatureType Nature { get; set; }
}

public class PutAccountGroupRequestDto
{
    [Required]
    [StringLength(100, MinimumLength = 1)]
    public required string Name { get; set; }
}

public class MergeAccountGroupRequestDto
{
    [Required]
    public required Guid TargetGroupId { get; set; }
}

public class PutAccountGroupCashRequestDto
{
    public required bool IsCash { get; set; }
}
