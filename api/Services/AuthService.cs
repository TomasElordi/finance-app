using api.Data;
using api.DTOs;
using api.Exceptions;
using api.Infrastructure;
using api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using System.Security.Cryptography;
using System.Text;

namespace api.Services;

public class AuthService(AppDbContext db, IJwtService jwtService, IRequestThrottle throttle, IConfiguration configuration, ITokenRevocationService revocation) : IAuthService
{
    // Said for an email that already has an account. It doesn't name the email or the
    // reason, and registrations that hit taken emails are limited per address (below), so
    // the form can't be used to go through a list of emails.
    public const string RegistrationFailedMessage =
        "No pudimos crear la cuenta con esos datos. Si ya tenés una, iniciá sesión.";

    // After this many registrations with a taken email from one address in the window,
    // that address can't register at all until the window ends.
    private const int MaxTakenEmails = 3;
    private static readonly TimeSpan TakenEmailWindow = TimeSpan.FromHours(1);

    public async Task<AuthResponseDto> RegisterAsync(RegisterRequestDto dto, string? clientAddress)
    {
        var takenKey = clientAddress is not null && RateLimiting.IsEnabled(configuration)
            ? "signup-taken:ip:" + clientAddress
            : null;
        if (takenKey is not null && await throttle.CountAsync(takenKey, TakenEmailWindow) >= MaxTakenEmails)
            throw new TooManyAttemptsException(RateLimiting.TooManyMessage);

        var email = NormalizeEmail(dto.Email);
        // Hashed before looking the email up, so a taken email doesn't answer faster.
        var hashed = new PasswordHasher<string>().HashPassword(null!, dto.Password);

        // Emails are compared without case, so "Ana@x.com" can't open a second account
        // next to "ana@x.com". Older rows may still have mixed case, hence lower() here.
        if (await db.Users.AnyAsync(u => u.Email.ToLower() == email))
            throw await EmailTakenAsync(takenKey);

        var user = new User { Id = Guid.NewGuid(), Name = dto.Name.Trim(), Email = email, Password = hashed };
        db.Users.Add(user);

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pgEx && pgEx.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            db.ChangeTracker.Clear();
            throw await EmailTakenAsync(takenKey);
        }

        return await IssueTokensAsync(user);
    }

    private async Task<Exception> EmailTakenAsync(string? takenKey)
    {
        if (takenKey is not null)
            await throttle.HitAsync(takenKey, TakenEmailWindow);
        return new DuplicateEmailException(RegistrationFailedMessage);
    }

    // Same message for an unknown email and a wrong password, so the login can't be used
    // to find out who has an account.
    public const string InvalidCredentialsMessage = "Email o contraseña incorrectos.";

    public async Task<AuthResponseDto> LoginAsync(LoginRequestDto dto, string clientAddress)
    {
        var user = await ValidateCredentialsAsync(dto.Email, dto.Password, clientAddress)
            ?? throw new ValidationException(InvalidCredentialsMessage);
        return await IssueTokensAsync(user);
    }

    public async Task<AuthResponseDto> RefreshAsync(string refreshToken)
    {
        var tokenHash = HashToken(refreshToken);
        var stored = await db.RefreshToken
            .Include(r => r.User)
            .FirstOrDefaultAsync(r => r.Token == tokenHash);

        if (stored == null || stored.ExpirationDate < DateTime.UtcNow)
            throw new ValidationException("Invalid or expired refresh token.");

        // The delete and the new token are saved together. If another request already used
        // this token, the delete finds no row and EF throws: that request won, this one gets
        // the same answer as for any used token.
        db.RefreshToken.Remove(stored);
        try
        {
            return await IssueTokensAsync(stored.User);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ValidationException("Invalid or expired refresh token.");
        }
    }

    // Refresh tokens are stored only as a SHA-256 hash (like the OAuth ones), so a leak
    // of the table doesn't hand out working tokens.
    private async Task<AuthResponseDto> IssueTokensAsync(User user)
    {
        var tokens = jwtService.GenerateTokens(user.Id, user.Name, user.Email);
        db.RefreshToken.Add(new RefreshToken { Id = Guid.NewGuid(), UserId = user.Id, Token = HashToken(tokens.RefreshToken), ExpirationDate = DateTime.UtcNow.AddDays(30) });
        await db.SaveChangesAsync();

        return new AuthResponseDto { AccessToken = tokens.AccessToken, RefreshToken = tokens.RefreshToken, User = new UserResponseDto { Id = user.Id, Name = user.Name, Email = user.Email } };
    }

    private static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    // Case-insensitive lookup. If old data has two accounts that differ only in case,
    // the exact spelling decides; otherwise neither matches.
    private async Task<User?> FindByEmailAsync(string email)
    {
        var normalized = NormalizeEmail(email);
        var matches = await db.Users.Where(u => u.Email.ToLower() == normalized).Take(2).ToListAsync();
        return matches.Count == 1 ? matches[0] : matches.FirstOrDefault(u => u.Email == email.Trim());
    }

    public async Task<User?> ValidateCredentialsAsync(string email, string password, string clientAddress)
    {
        await RecordAttemptAsync(email, clientAddress);
        var user = await FindByEmailAsync(email);
        // Unknown emails still pay for a hash check, so the response time doesn't tell
        // them apart from a wrong password.
        var verified = new PasswordHasher<string>()
            .VerifyHashedPassword(null!, user?.Password ?? DummyHash.Value, password) != PasswordVerificationResult.Failed;
        // A failure is already recorded: the attempt stays in the table.
        if (user is null || !verified)
            return null;
        await ClearFailuresAsync(email, clientAddress);
        return user;
    }

    private static readonly Lazy<string> DummyHash =
        new(() => new PasswordHasher<string>().HashPassword(null!, Guid.NewGuid().ToString()));

    // ---------- Login throttling ----------
    // Failed logins are counted per email and client address. After MaxFailures within
    // FailureWindow from one address, that address can't log in to the account (even with
    // the right password) until the oldest failure ages out. The owner, from another
    // address, is not affected: guessing someone's email is not enough to lock them out.
    // On top of that, MaxFailuresPerEmail from all addresses together lock the account for
    // everyone, so guessing from many addresses at once still runs into a ceiling.
    // login_failures holds the failures plus the attempts still being checked.

    private const int MaxFailures = 5;
    private const int MaxFailuresPerEmail = 50;
    private static readonly TimeSpan FailureWindow = TimeSpan.FromMinutes(15);

    private const string TooManyFailuresMessage = "Demasiados intentos fallidos. Probá de nuevo en 15 minutos.";

    private static string ThrottleKey(string email) => email.Trim().ToLowerInvariant();

    // Records the attempt before the password is checked, and counts only after that insert
    // is committed. Attempts sent in parallel therefore see each other: whichever is sixth to
    // be recorded within the window finds at least six rows and is refused, even if no other
    // attempt has finished yet. (Checking first and recording at the end let every parallel
    // guess through.) A refused attempt removes its row, so hammering a locked email doesn't
    // push the end of the lockout further away. A lock per email would also work, but every
    // waiting request would hold a database connection meanwhile.
    private async Task RecordAttemptAsync(string email, string clientAddress)
    {
        var key = ThrottleKey(email);
        var since = DateTime.UtcNow - FailureWindow;
        // Expired rows of every email go too, so guesses at made-up emails don't pile up.
        await db.LoginFailures.Where(f => f.CreatedAt <= since).ExecuteDeleteAsync();

        var attempt = new LoginFailure { Id = Guid.NewGuid(), Email = key, Address = clientAddress, CreatedAt = DateTime.UtcNow };
        db.LoginFailures.Add(attempt);
        await db.SaveChangesAsync();

        var recent = db.LoginFailures.Where(f => f.Email == key && f.CreatedAt > since);
        var counts = await recent
            .GroupBy(_ => 1)
            .Select(g => new { All = g.Count(), FromAddress = g.Count(f => f.Address == clientAddress) })
            .SingleAsync();
        if (counts.FromAddress > MaxFailures || counts.All > MaxFailuresPerEmail)
        {
            await db.LoginFailures.Where(f => f.Id == attempt.Id).ExecuteDeleteAsync();
            throw new TooManyAttemptsException(TooManyFailuresMessage);
        }
    }

    // A successful login clears the failures from its own address only: it says nothing
    // about the attempts made from elsewhere.
    private Task ClearFailuresAsync(string email, string clientAddress)
    {
        var key = ThrottleKey(email);
        return db.LoginFailures.Where(f => f.Email == key && f.Address == clientAddress).ExecuteDeleteAsync();
    }

    // Ends this session's refresh token only: other devices stay signed in. A token of
    // another user, or one already used, is ignored. Expired tokens of the user go too.
    public async Task LogoutAsync(Guid userId, string? refreshToken)
    {
        var now = DateTime.UtcNow;
        var hash = string.IsNullOrEmpty(refreshToken) ? null : HashToken(refreshToken);
        await db.RefreshToken
            .Where(r => r.UserId == userId && (r.Token == hash || r.ExpirationDate < now))
            .ExecuteDeleteAsync();
    }

    public const string WrongCurrentPasswordMessage = "La contraseña actual es incorrecta.";

    // Asks for the current password (with the same per-account lockout as the login), then
    // closes every session: web and MCP. The user signs in again with the new password.
    public async Task ChangePasswordAsync(Guid userId, ChangePasswordRequestDto dto, string clientAddress)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId)
            ?? throw new NotFoundException("User not found.");

        if (dto.NewPassword == dto.CurrentPassword)
            throw new ValidationException("La contraseña nueva tiene que ser distinta de la actual.");
        if (await ValidateCredentialsAsync(user.Email, dto.CurrentPassword, clientAddress) is null)
            throw new ValidationException(WrongCurrentPasswordMessage);

        user.Password = new PasswordHasher<string>().HashPassword(null!, dto.NewPassword);
        await db.SaveChangesAsync();

        await revocation.RevokeWebSessionsAsync(userId);
        await revocation.RevokeMcpClientsAsync(userId);
    }
}
