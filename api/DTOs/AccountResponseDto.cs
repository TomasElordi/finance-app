namespace api.DTOs;
using api.Models.Enums;

public class AccountResponseDto
{
    public required Guid Id { get; set; }
    public required string Name { get; set; }
    public required NatureType Nature { get; set; }
    public required decimal Balance { get; set; }
    public required Guid GroupId { get; set; }
    public required string GroupName { get; set; }
    public required bool Archived { get; set; }
}
