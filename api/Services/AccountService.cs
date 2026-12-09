using api.Data;
using api.DTOs;
using api.Exceptions;
using api.Infrastructure;
using api.Models;
using api.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace api.Services;

public class AccountService(AppDbContext db, TimeProvider clock) : IAccountService
{
    // Created by the month closing, which finds it by name, so it can't be renamed.
    public const string RetainedEarningsAccountName = "Resultados Anteriores";

    public async Task<List<AccountResponseDto>> GetAccountsAsync(Guid userId) =>
        await db.Accounts
            .Where(a => a.UserId == userId)
            .OrderBy(a => a.Group.Name).ThenBy(a => a.Name)
            .Select(a => new AccountResponseDto
            {
                Id = a.Id,
                Name = a.Name,
                Nature = a.Nature,
                Balance = a.Balance,
                GroupId = a.GroupId,
                GroupName = a.Group.Name,
                Archived = a.Archived,
                ExpectedDay = a.ExpectedDay
            })
            .ToListAsync();

    // Validated here, not only in the DTOs, because MCP tools call these without going
    // through model binding.
    private static string ValidateName(string? raw)
    {
        var name = raw?.Trim() ?? "";
        if (name.Length is < 1 or > 100)
            throw new ValidationException("Name is required and can't exceed 100 characters.");
        return name;
    }

    private static void ValidateNature(NatureType nature)
    {
        if (!Enum.IsDefined(nature))
            throw new ValidationException("Invalid account nature.");
    }

    private Task<Account?> FindAccountByNameAsync(Guid userId, NatureType nature, string name, Guid? exceptId = null)
    {
        var lowered = name.ToLower();
        return db.Accounts.FirstOrDefaultAsync(a => a.UserId == userId && a.Nature == nature && a.Name.ToLower() == lowered && a.Id != exceptId);
    }

    private static ConflictException NameTaken(Account existing) =>
        new(existing.Archived
            ? $"There's already an archived {existing.Nature} account named \"{existing.Name}\". Unarchive it instead."
            : $"There's already a {existing.Nature} account named \"{existing.Name}\".");

    // An archived account is frozen. Shared by every write that moves an account's balance or
    // points at it (entries, card purchases), so REST and MCP reject them the same way.
    internal static void EnsureAccountsActive(IEnumerable<Account> accounts)
    {
        if (accounts.FirstOrDefault(a => a.Archived) is { } archived)
            throw new ValidationException($"La cuenta \"{archived.Name}\" está archivada. Desarchivala primero.");
    }

    private Task<AccountGroup?> FindGroupByNameAsync(Guid userId, NatureType nature, string name)
    {
        var lowered = name.ToLower();
        return db.AccountGroups.FirstOrDefaultAsync(g => g.UserId == userId && g.Nature == nature && g.Name.ToLower() == lowered);
    }

    // Another user's rubro is reported as missing, so ids can't be probed.
    private async Task<AccountGroup> GetOwnGroupAsync(Guid userId, Guid groupId) =>
        await db.AccountGroups.FirstOrDefaultAsync(g => g.Id == groupId && g.UserId == userId)
            ?? throw new NotFoundException("Rubro not found.");

    private static void EnsureNotArchived(AccountGroup group)
    {
        if (group.Archived)
            throw new ValidationException($"The rubro \"{group.Name}\" is archived. Unarchive it first.");
    }

    private static void EnsureSameNature(AccountGroup group, NatureType nature)
    {
        if (group.Nature != nature)
            throw new ValidationException($"The rubro \"{group.Name}\" is {group.Nature}; the account must be of the same nature.");
    }

    public async Task<AccountResponseDto> CreateAccountAsync(Guid userId, PostAccountRequestDto dto)
    {
        var name = ValidateName(dto.Name);
        ValidateNature(dto.Nature);

        await using var tx = await db.Database.BeginTransactionAsync();
        await AccountLock.AcquireAsync(db, userId);

        if (await FindAccountByNameAsync(userId, dto.Nature, name) is { } existing)
            throw NameTaken(existing);

        AccountGroup group;
        if (dto.GroupId is { } groupId)
        {
            group = await GetOwnGroupAsync(userId, groupId);
            EnsureSameNature(group, dto.Nature);
        }
        else
        {
            // No rubro given: the one of the same name, as the migration did for existing accounts.
            group = await FindGroupByNameAsync(userId, dto.Nature, name)
                ?? NewGroup(userId, name, dto.Nature);
        }
        EnsureNotArchived(group);

        var account = new Account { Id = Guid.NewGuid(), Name = name, Nature = dto.Nature, UserId = userId, GroupId = group.Id };
        db.Accounts.Add(account);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return ToDto(account, group);
    }

    public async Task<AccountResponseDto> UpdateAccountAsync(Guid userId, Guid accountId, PutAccountRequestDto dto)
    {
        var name = ValidateName(dto.Name);

        await using var tx = await db.Database.BeginTransactionAsync();
        await AccountLock.AcquireAsync(db, userId);

        var account = await db.Accounts.FirstOrDefaultAsync(a => a.Id == accountId && a.UserId == userId)
            ?? throw new NotFoundException("Account not found.");
        var group = await GetOwnGroupAsync(userId, dto.GroupId);
        EnsureSameNature(group, account.Nature);
        // Only moves into an archived rubro are rejected: an archived account can still be
        // renamed in the archived rubro it's in.
        if (group.Id != account.GroupId)
            EnsureNotArchived(group);

        if (name != account.Name)
        {
            if (account.Name == RetainedEarningsAccountName && account.Nature == NatureType.Equity)
                throw new ValidationException($"\"{RetainedEarningsAccountName}\" is used by the month closing and can't be renamed.");
            if (await FindAccountByNameAsync(userId, account.Nature, name, account.Id) is { } existing)
                throw NameTaken(existing);
        }

        // A direct update, so it doesn't check Balance (a concurrency token that entries move
        // under the journal lock, not this one).
        await db.Accounts
            .Where(a => a.Id == account.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Name, name).SetProperty(a => a.GroupId, group.Id));
        await tx.CommitAsync();
        account.Name = name;
        return ToDto(account, group);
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
        if (await db.Budgets.AnyAsync(b => b.AccountId == accountId))
            throw new ConflictException("Cannot delete an account that has budgets. Remove its budget from those months first, or archive it.");
        if (await db.CreditCards.AnyAsync(c => c.PaymentAccountId == accountId || c.LiabilityAccountId == accountId))
            throw new ConflictException("Cannot delete an account used by a credit card. Change the card's accounts first.");
        if (await db.CashflowEvents.AnyAsync(e => e.AccountId == accountId || e.CounterpartAccountId == accountId))
            throw new ConflictException("Cannot delete an account used by a cash flow event. Change or delete those events first.");

        // Its rubro stays, even if empty: it's deleted or merged explicitly.
        db.Accounts.Remove(account);
        await db.SaveChangesAsync();
        return true;
    }

    // Archiving hides an account the user no longer uses and freezes it, keeping its entries
    // and past reports. Only with a zero balance, so hiding it hides no money, and with no
    // running card purchase that would keep charging to it. Under the journal lock, so no entry
    // moves its balance meanwhile, and the account lock, so its rubro can't be archived at the
    // same time. Journal first, like the month closing, so the two can't deadlock.
    public async Task<AccountResponseDto> SetAccountArchivedAsync(Guid userId, Guid accountId, bool archived)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await JournalLock.AcquireAsync(db, userId);
        await AccountLock.AcquireAsync(db, userId);

        var account = await db.Accounts
            .Include(a => a.Group)
            .FirstOrDefaultAsync(a => a.Id == accountId && a.UserId == userId)
            ?? throw new NotFoundException("Account not found.");

        if (archived && !account.Archived)
        {
            if (account.Balance != 0)
                throw new ValidationException(account.Nature is NatureType.Income or NatureType.Expense
                    ? $"The account \"{account.Name}\" has a balance. Only an account with a zero balance can be archived: close the month first."
                    : $"The account \"{account.Name}\" has a balance. Only an account with a zero balance can be archived.");

            var (year, month) = ArgentinaTime.CurrentPeriod(clock);
            var running = await CardService.RunningFrom(
                    db.CardItems.Where(i => i.UserId == userId && i.AccountId == account.Id),
                    CardService.MonthIndex(year, month))
                .OrderBy(i => i.Name)
                .Select(i => i.Name)
                .Take(3)
                .ToListAsync();
            if (running.Count > 0)
                throw new ValidationException(
                    $"The account \"{account.Name}\" is used by card purchases that are still running: {string.Join(", ", running.Select(n => $"\"{n}\""))}. Change their account or wait until they end.");
        }
        else if (!archived && account.Archived && account.Group.Archived)
        {
            throw new ValidationException(
                $"The account \"{account.Name}\" is in the archived rubro \"{account.Group.Name}\". Unarchive the rubro or move the account to another one first.");
        }

        // A direct update, so it doesn't check Balance (a concurrency token).
        await db.Accounts
            .Where(a => a.Id == account.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Archived, archived));
        await tx.CommitAsync();
        account.Archived = archived;
        return ToDto(account, account.Group);
    }

    // The day of the month an expense account's budget is usually paid, for the cash flow.
    // Null spreads its budget over the month.
    public async Task<AccountResponseDto> SetExpectedDayAsync(Guid userId, Guid accountId, int? expectedDay)
    {
        if (expectedDay is < 1 or > 31)
            throw new ValidationException("The expected day must be between 1 and 31.");

        var account = await db.Accounts
            .Include(a => a.Group)
            .FirstOrDefaultAsync(a => a.Id == accountId && a.UserId == userId)
            ?? throw new NotFoundException("Account not found.");
        if (account.Nature != NatureType.Expense)
            throw new ValidationException("Only expense accounts have an expected payment day.");

        account.ExpectedDay = expectedDay;
        await db.SaveChangesAsync();
        return ToDto(account, account.Group);
    }

    // ---- Rubros ----

    // Marks an Asset rubro as cash ("Disponibilidades"): its accounts are the ones the cash
    // flow follows.
    public async Task<AccountGroupResponseDto> SetGroupIsCashAsync(Guid userId, Guid groupId, bool isCash)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await AccountLock.AcquireAsync(db, userId);

        var group = await GetOwnGroupAsync(userId, groupId);
        if (isCash && group.Nature != NatureType.Asset)
            throw new ValidationException("Only Asset rubros can be cash (Disponibilidades).");

        group.IsCash = isCash;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return await GetGroupDtoAsync(group.Id);
    }

    public async Task<List<AccountGroupResponseDto>> GetGroupsAsync(Guid userId) =>
        await db.AccountGroups
            .Where(g => g.UserId == userId)
            .OrderBy(g => g.Nature).ThenBy(g => g.Name)
            .Select(g => new AccountGroupResponseDto
            {
                Id = g.Id,
                Name = g.Name,
                Nature = g.Nature,
                Balance = g.Accounts.Sum(a => a.Balance),
                AccountCount = g.Accounts.Count,
                Archived = g.Archived,
                IsCash = g.IsCash
            })
            .ToListAsync();

    public async Task<AccountGroupResponseDto> CreateGroupAsync(Guid userId, PostAccountGroupRequestDto dto)
    {
        var name = ValidateName(dto.Name);
        ValidateNature(dto.Nature);

        await using var tx = await db.Database.BeginTransactionAsync();
        await AccountLock.AcquireAsync(db, userId);

        if (await FindGroupByNameAsync(userId, dto.Nature, name) is { } existing)
            throw new ConflictException(existing.Archived
                ? $"There's already an archived {dto.Nature} rubro named \"{name}\". Unarchive it instead."
                : $"There's already a {dto.Nature} rubro named \"{name}\".");

        var group = NewGroup(userId, name, dto.Nature);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return await GetGroupDtoAsync(group.Id);
    }

    public async Task<AccountGroupResponseDto> RenameGroupAsync(Guid userId, Guid groupId, PutAccountGroupRequestDto dto)
    {
        var name = ValidateName(dto.Name);

        await using var tx = await db.Database.BeginTransactionAsync();
        await AccountLock.AcquireAsync(db, userId);

        var group = await GetOwnGroupAsync(userId, groupId);
        if (await FindGroupByNameAsync(userId, group.Nature, name) is { } existing && existing.Id != group.Id)
            throw new ConflictException($"There's already a {group.Nature} rubro named \"{name}\".");

        group.Name = name;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return await GetGroupDtoAsync(group.Id);
    }

    public async Task<bool> DeleteGroupAsync(Guid userId, Guid groupId)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await AccountLock.AcquireAsync(db, userId);

        await BudgetLock.AcquireAsync(db, userId);

        var group = await db.AccountGroups.FirstOrDefaultAsync(g => g.Id == groupId && g.UserId == userId);
        if (group == null)
            return false;
        if (await db.Accounts.AnyAsync(a => a.GroupId == groupId))
            throw new ConflictException("Cannot delete a rubro that has accounts. Move them to another rubro or merge it.");

        db.AccountGroups.Remove(group);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return true;
    }

    // Moves every account of the source rubro into the target, with their budgets, and deletes
    // the source.
    public async Task<AccountGroupResponseDto> MergeGroupAsync(Guid userId, Guid sourceGroupId, Guid targetGroupId)
    {
        if (sourceGroupId == targetGroupId)
            throw new ValidationException("A rubro can't be merged into itself.");

        await using var tx = await db.Database.BeginTransactionAsync();
        await AccountLock.AcquireAsync(db, userId);
        await BudgetLock.AcquireAsync(db, userId);

        var source = await GetOwnGroupAsync(userId, sourceGroupId);
        var target = await GetOwnGroupAsync(userId, targetGroupId);
        if (source.Nature != target.Nature)
            throw new ValidationException("Only rubros of the same nature can be merged.");
        EnsureNotArchived(target);

        await db.Accounts
            .Where(a => a.UserId == userId && a.GroupId == source.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.GroupId, target.Id));

        // Budgets belong to the accounts, so they move with them.
        db.AccountGroups.Remove(source);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return await GetGroupDtoAsync(target.Id);
    }

    // Archiving hides a rubro the user no longer uses without losing the months where it had a
    // budget. Only one whose accounts are all archived: an active account's spending would be
    // hidden otherwise. Under both locks, so no account, unarchived account or budget lands in
    // it while it's being archived.
    public async Task<AccountGroupResponseDto> SetGroupArchivedAsync(Guid userId, Guid groupId, bool archived)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await AccountLock.AcquireAsync(db, userId);
        await BudgetLock.AcquireAsync(db, userId);

        var group = await GetOwnGroupAsync(userId, groupId);
        if (archived && !group.Archived && await db.Accounts.AnyAsync(a => a.GroupId == group.Id && !a.Archived))
            throw new ValidationException(
                $"The rubro \"{group.Name}\" has active accounts. Only a rubro whose accounts are all archived can be archived: archive or move its accounts, or merge it first.");

        group.Archived = archived;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return await GetGroupDtoAsync(group.Id);
    }

    private AccountGroup NewGroup(Guid userId, string name, NatureType nature)
    {
        var group = new AccountGroup { Id = Guid.NewGuid(), UserId = userId, Name = name, Nature = nature };
        db.AccountGroups.Add(group);
        return group;
    }

    private Task<AccountGroupResponseDto> GetGroupDtoAsync(Guid groupId) =>
        db.AccountGroups
            .Where(g => g.Id == groupId)
            .Select(g => new AccountGroupResponseDto
            {
                Id = g.Id,
                Name = g.Name,
                Nature = g.Nature,
                Balance = g.Accounts.Sum(a => a.Balance),
                AccountCount = g.Accounts.Count,
                Archived = g.Archived,
                IsCash = g.IsCash
            })
            .SingleAsync();

    private static AccountResponseDto ToDto(Account account, AccountGroup group) => new()
    {
        Id = account.Id,
        Name = account.Name,
        Nature = account.Nature,
        Balance = account.Balance,
        GroupId = group.Id,
        GroupName = group.Name,
        Archived = account.Archived,
        ExpectedDay = account.ExpectedDay
    };
}
