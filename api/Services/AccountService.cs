using api.Data;
using api.DTOs;
using api.Exceptions;
using api.Models;
using Mapster;
using Microsoft.EntityFrameworkCore;

namespace api.Services;

public class AccountService(AppDbContext db) : IAccountService
{
    public async Task<List<AccountResponseDto>> GetAccountsAsync(Guid userId)
    {
        var accounts = await db.Accounts.Where(a => a.UserId == userId).ToListAsync();
        return accounts.Adapt<List<AccountResponseDto>>();
    }

    public async Task<AccountResponseDto> CreateAccountAsync(Guid userId, PostAccountRequestDto dto)
    {
        // Validated here, not only in the DTO, because MCP tools call this without going
        // through model binding.
        var name = dto.Name?.Trim() ?? "";
        if (name.Length is < 1 or > 100)
            throw new ValidationException("Name is required and can't exceed 100 characters.");
        if (!Enum.IsDefined(dto.Nature))
            throw new ValidationException("Invalid account nature.");
        var lowered = name.ToLower();
        if (await db.Accounts.AnyAsync(a => a.UserId == userId && a.Nature == dto.Nature && a.Name.ToLower() == lowered))
            throw new ConflictException($"There's already a {dto.Nature} account named \"{name}\".");

        var account = new Account { Id = Guid.NewGuid(), Name = name, Nature = dto.Nature, UserId = userId };
        db.Accounts.Add(account);
        await db.SaveChangesAsync();
        return new AccountResponseDto { Id = account.Id, Name = account.Name, Nature = account.Nature, Balance = account.Balance };
    }

    public async Task<bool> DeleteAccountAsync(Guid userId, Guid accountId)
    {
        // Another user's account is reported as missing, so ids can't be probed.
        var account = await db.Accounts.FirstOrDefaultAsync(a => a.Id == accountId && a.UserId == userId);
        if (account == null)
            return false;

        var hasEntryLines = await db.EntryLines.AnyAsync(el => el.AccountId == accountId);
        if (hasEntryLines)
            throw new ConflictException("Cannot delete an account that has associated journal entries.");

        db.Accounts.Remove(account);
        await db.SaveChangesAsync();
        return true;
    }
}
