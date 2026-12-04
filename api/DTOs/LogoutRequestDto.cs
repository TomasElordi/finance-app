namespace api.DTOs;

public class LogoutRequestDto
{
    // The refresh token of the session being closed. Optional: without it only the access
    // token is revoked.
    public string? RefreshToken { get; set; }
}
