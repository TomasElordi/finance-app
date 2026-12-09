namespace api.Models;
using System.ComponentModel.DataAnnotations;

public class User
{
    [Key]
    public required Guid Id { get; set; } 

    public required string Name { get; set; }

    public required string Password { get; set; }
    
    public required string Email { get; set;}

    // "Disconnect MCP clients": access tokens issued to OAuth clients at or before this
    // moment are rejected, and their refresh tokens are deleted.
    public DateTime? McpTokensRevokedAt { get; set; }

    // "Close all sessions" and password changes: web access tokens issued at or before this
    // moment are rejected, and the web refresh tokens are deleted.
    public DateTime? WebTokensRevokedAt { get; set; }

    // Minimum cash the user wants to keep: the cash flow flags the days that go below it.
    public decimal? CashCushion { get; set; }
}
