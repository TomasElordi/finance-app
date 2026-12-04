using api.DTOs;

namespace api.Services;

public interface IAuthService
{
    // clientAddress (ClientAddress.Resolve) is null when the API can't tell web visitors
    // apart; the per-address limit on taken emails is then skipped.
    Task<AuthResponseDto> RegisterAsync(RegisterRequestDto dto, string? clientAddress);
    Task<AuthResponseDto> LoginAsync(LoginRequestDto dto, string clientAddress);
    Task<AuthResponseDto> RefreshAsync(string refreshToken);
    Task LogoutAsync(Guid userId, string? refreshToken);
    Task ChangePasswordAsync(Guid userId, ChangePasswordRequestDto dto, string clientAddress);
    // Checks email and password without issuing tokens. Null when they don't match.
    Task<api.Models.User?> ValidateCredentialsAsync(string email, string password, string clientAddress);
}
