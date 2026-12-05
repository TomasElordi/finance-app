using api.Data;
using api.DTOs;
using api.Exceptions;
using api.Infrastructure;
using api.Models;
using api.Models.Enums;
using Mapster;
using Microsoft.EntityFrameworkCore;

namespace api.Services;

public class EntryService(AppDbContext db, TimeProvider clock) : IEntryService
{
    private static readonly HashSet<NatureType> DebitNormalNatures = [NatureType.Asset, NatureType.Expense];
    private const string RetainedEarningsAccountName = AccountService.RetainedEarningsAccountName;
    // Upper bounds for one request, so a single call can't make the API do unbounded work.
    public const int MaxLinesPerEntry = 50;
    public const int MaxEntriesPerBulk = 200;

    private static void ValidateLineCount(int count, int? position = null)
    {
        if (count <= MaxLinesPerEntry) return;
        throw new ValidationException(position is null
            ? $"An entry can't have more than {MaxLinesPerEntry} lines."
            : $"El asiento en la posición {position} tiene más de {MaxLinesPerEntry} líneas.");
    }

    // Writes to one user's journal run one at a time (see JournalLock). Two closings of the
    // same month can't both pass the "already closed" check either.
    private Task LockJournalAsync(Guid userId) => JournalLock.AcquireAsync(db, userId);

    // The first instant after the user's last closed month, or null if they never closed one.
    // Closing entries are dated on the last day of the month they close, at 00:00 UTC.
    private async Task<DateTime?> ClosedUntilAsync(Guid userId)
    {
        var lastClosing = await db.Entries
            .Where(e => e.UserId == userId && e.IsClosing)
            .MaxAsync(e => (DateTime?)e.Date);
        return lastClosing?.Date.AddDays(1);
    }

    // A closed month's result was already moved to "Resultados Anteriores": changing its
    // entries would leave the closing out of date. To change it, delete the closings from the
    // latest one back to that month, which reopens them, and close again.
    internal static void EnsureMonthIsOpen(DateTime date, DateTime? closedUntil, int? position = null)
    {
        if (closedUntil is not { } limit || date >= limit) return;
        var reason = $"el mes {date:MM/yyyy} ya está cerrado. Para modificarlo, borrá los cierres desde el último hasta ese mes y volvé a cerrar.";
        throw new ValidationException(position is null
            ? char.ToUpperInvariant(reason[0]) + reason[1..]
            : $"El asiento en la posición {position} no se puede cargar: {reason}");
    }

    // An archived account is frozen: no entry, old or new, can move its balance. Checked here,
    // under the journal lock, on the accounts this already loads, so an account archived while
    // the request was being validated can't slip through. Only the month closing skips it: it
    // has to close every result account of the month, and an account archived with a zero
    // balance has nothing left to close unless the current month cancelled the previous one.
    private async Task ApplyBalanceDeltasAsync(IEnumerable<EntryLine> lines, bool reverse = false, bool allowArchived = false)
    {
        var accountIds = lines.Select(l => l.AccountId).Distinct().ToList();
        var accounts = await db.Accounts
            .Where(a => accountIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id);
        if (!allowArchived)
            AccountService.EnsureAccountsActive(accounts.Values);

        foreach (var line in lines)
        {
            var account = accounts[line.AccountId];
            bool isDebitNormal = DebitNormalNatures.Contains(account.Nature);
            decimal delta = (isDebitNormal == (line.Type == EntryLineType.Debit)) ? line.Amount : -line.Amount;
            account.Balance += reverse ? -delta : delta;
        }
    }

    public async Task<GetEntriesResponseDto> GetEntriesAsync(Guid userId, int page, int pageSize)
    {
        var query = db.Entries.Where(e => e.UserId == userId);

        var totalCount = await query.CountAsync();

        var entries = await query
            .OrderByDescending(e => e.Date)
            .ThenByDescending(e => e.Id)
            .Skip((int)Math.Min((long)(page - 1) * pageSize, int.MaxValue))
            .Take(pageSize)
            .Include(e => e.EntryLines)
            .ToListAsync();

        return new GetEntriesResponseDto
        {
            Entries = entries.Adapt<List<EntryResponseDto>>(),
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };
    }

    public async Task<EntryResponseDto?> GetEntryAsync(Guid userId, Guid entryId)
    {
        var entry = await db.Entries
            .Include(e => e.EntryLines)
            .Where(e => e.Id == entryId && e.UserId == userId)
            .FirstOrDefaultAsync();
        return entry?.Adapt<EntryResponseDto>();
    }

    public async Task<EntryResponseDto> CreateEntryAsync(Guid userId, PostEntryRequestDto dto)
    {
        if (!dto.EntryLines.Any())
            throw new ValidationException("Entry must have at least one line.");
        ValidateLineCount(dto.EntryLines.Count);

        var accountIds = dto.EntryLines.Select(l => l.AccountId).Distinct();
        var validAccounts = await db.Accounts
            .Where(a => a.UserId == userId && accountIds.Contains(a.Id))
            .Select(a => a.Id)
            .ToListAsync();
        if (validAccounts.Count != accountIds.Count())
            throw new ValidationException("One or more accounts are invalid.");

        var entry = new Entry
        {
            Id = Guid.NewGuid(),
            Date = ValidateDate(dto.Date),
            Title = dto.Title,
            UserId = userId,
            Description = dto.Description
        };

        decimal sum = 0;
        foreach (var lineDto in dto.EntryLines)
        {
            ValidateAmount(lineDto.Amount);
            ValidateLineType(lineDto.Type);

            var line = new EntryLine { Id = Guid.NewGuid(), AccountId = lineDto.AccountId, Amount = lineDto.Amount, Type = lineDto.Type, EntryId = entry.Id };
            sum += lineDto.Type == EntryLineType.Credit ? lineDto.Amount : -lineDto.Amount;
            entry.EntryLines.Add(line);
        }

        if (sum != 0)
            throw new ValidationException("This entry is out of balance. Check your debit and credit amounts.");

        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            await LockJournalAsync(userId);
            EnsureMonthIsOpen(entry.Date, await ClosedUntilAsync(userId));
            await ApplyBalanceDeltasAsync(entry.EntryLines);
            db.Entries.Add(entry);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            await tx.RollbackAsync();
            throw new ConflictException("Account balance was modified concurrently. Please retry.");
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }

        return new EntryResponseDto { Id = entry.Id, Date = entry.Date, IsClosing = entry.IsClosing, Title = entry.Title, Description = entry.Description, EntryLines = entry.EntryLines.Adapt<List<EntryLineResponseDto>>() };
    }

    public async Task<List<EntryResponseDto>> CreateEntriesAsync(Guid userId, ICollection<PostEntryRequestDto> dtos)
    {
        if (!dtos.Any())
            throw new ValidationException("Debe incluir al menos un asiento.");
        if (dtos.Count > MaxEntriesPerBulk)
            throw new ValidationException($"No se pueden cargar más de {MaxEntriesPerBulk} asientos por vez.");

        var accountIds = dtos.SelectMany(d => d.EntryLines.Select(l => l.AccountId)).Distinct().ToList();
        var validAccountIds = (await db.Accounts
            .Where(a => a.UserId == userId && accountIds.Contains(a.Id))
            .Select(a => a.Id)
            .ToListAsync())
            .ToHashSet();

        var entries = new List<Entry>();
        var position = 0;
        foreach (var dto in dtos)
        {
            position++;

            if (!dto.EntryLines.Any())
                throw new ValidationException($"El asiento en la posición {position} debe tener al menos una línea.");
            ValidateLineCount(dto.EntryLines.Count, position);

            var entry = new Entry
            {
                Id = Guid.NewGuid(),
                Date = ValidateDate(dto.Date),
                Title = dto.Title,
                UserId = userId,
                Description = dto.Description
            };

            decimal sum = 0;
            foreach (var lineDto in dto.EntryLines)
            {
                if (!validAccountIds.Contains(lineDto.AccountId))
                    throw new ValidationException($"El asiento en la posición {position} hace referencia a una cuenta inválida.");

                if (lineDto.Amount <= 0)
                    throw new ValidationException($"El asiento en la posición {position} tiene un monto inválido.");
                ValidateAmount(lineDto.Amount);
                ValidateLineType(lineDto.Type);

                var line = new EntryLine { Id = Guid.NewGuid(), AccountId = lineDto.AccountId, Amount = lineDto.Amount, Type = lineDto.Type, EntryId = entry.Id };
                sum += lineDto.Type == EntryLineType.Credit ? lineDto.Amount : -lineDto.Amount;
                entry.EntryLines.Add(line);
            }

            if (sum != 0)
                throw new ValidationException($"El asiento en la posición {position} está desbalanceado. Verificá los montos de débito y crédito.");

            entries.Add(entry);
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            await LockJournalAsync(userId);
            var closedUntil = await ClosedUntilAsync(userId);
            for (var i = 0; i < entries.Count; i++)
                EnsureMonthIsOpen(entries[i].Date, closedUntil, i + 1);
            await ApplyBalanceDeltasAsync(entries.SelectMany(e => e.EntryLines));
            db.Entries.AddRange(entries);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            await tx.RollbackAsync();
            throw new ConflictException("Account balance was modified concurrently. Please retry.");
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }

        return entries.Select(entry => new EntryResponseDto
        {
            Id = entry.Id,
            Date = entry.Date,
            Title = entry.Title,
            Description = entry.Description,
            EntryLines = entry.EntryLines.Adapt<List<EntryLineResponseDto>>()
        }).ToList();
    }

    public async Task<EntryResponseDto?> UpdateEntryAsync(Guid userId, Guid entryId, PutEntryRequestDto dto)
    {
        var entry = await db.Entries
            .Include(e => e.EntryLines)
            .Where(e => e.Id == entryId && e.UserId == userId)
            .FirstOrDefaultAsync();

        if (entry == null)
            return null;

        if (entry.IsClosing)
            throw new ValidationException("Los asientos de cierre no se pueden editar. Para reabrir el mes, borrá el último cierre.");

        var newDate = ValidateDate(dto.Date);

        if (!dto.EntryLines.Any())
            throw new ValidationException("Entry must have at least one line.");
        ValidateLineCount(dto.EntryLines.Count);

        var accountIds = dto.EntryLines.Select(l => l.AccountId).Distinct();
        var validAccounts = await db.Accounts
            .Where(a => a.UserId == userId && accountIds.Contains(a.Id))
            .Select(a => a.Id)
            .ToListAsync();
        if (validAccounts.Count != accountIds.Count())
            throw new ValidationException("One or more accounts are invalid.");

        decimal sum = 0;
        var newLines = new List<EntryLine>();
        foreach (var lineDto in dto.EntryLines)
        {
            ValidateAmount(lineDto.Amount);
            ValidateLineType(lineDto.Type);

            sum += lineDto.Type == EntryLineType.Credit ? lineDto.Amount : -lineDto.Amount;
            newLines.Add(new EntryLine { Id = Guid.NewGuid(), AccountId = lineDto.AccountId, Amount = lineDto.Amount, Type = lineDto.Type, EntryId = entry.Id });
        }

        if (sum != 0)
            throw new ValidationException("This entry is out of balance. Check your debit and credit amounts.");

        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            await LockJournalAsync(userId);
            // Both ends: an entry can't be moved out of a closed month, nor into one.
            var closedUntil = await ClosedUntilAsync(userId);
            EnsureMonthIsOpen(entry.Date, closedUntil);
            EnsureMonthIsOpen(newDate, closedUntil);

            await ApplyBalanceDeltasAsync(entry.EntryLines, reverse: true);
            await ApplyBalanceDeltasAsync(newLines);

            entry.Title = dto.Title;
            entry.Description = dto.Description;
            entry.Date = newDate;

            db.EntryLines.RemoveRange(entry.EntryLines);
            db.EntryLines.AddRange(newLines);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            await tx.RollbackAsync();
            throw new ConflictException("Account balance was modified concurrently. Please retry.");
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }

        return new EntryResponseDto { Id = entry.Id, Date = entry.Date, IsClosing = entry.IsClosing, Title = entry.Title, Description = entry.Description, EntryLines = newLines.Adapt<List<EntryLineResponseDto>>() };
    }

    public async Task<bool> DeleteEntryAsync(Guid userId, Guid entryId)
    {
        var entry = await db.Entries
            .Include(e => e.EntryLines)
            .Where(e => e.Id == entryId && e.UserId == userId)
            .FirstOrDefaultAsync();

        if (entry == null)
            return false;

        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            await LockJournalAsync(userId);
            if (entry.IsClosing)
            {
                // Deleting the latest closing reopens its month. An older one can't go:
                // the later closings were computed on top of it.
                var hasLaterClosing = await db.Entries.AnyAsync(e =>
                    e.UserId == userId && e.IsClosing && e.Id != entry.Id && e.Date >= entry.Date);
                if (hasLaterClosing)
                    throw new ValidationException("Solo se puede borrar el último cierre. Borrá primero los cierres posteriores.");
            }
            else
            {
                EnsureMonthIsOpen(entry.Date, await ClosedUntilAsync(userId));
            }

            await ApplyBalanceDeltasAsync(entry.EntryLines, reverse: true);
            db.Entries.Remove(entry);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            await tx.RollbackAsync();
            throw new ConflictException("Account balance was modified concurrently. Please retry.");
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }

        return true;
    }

    public async Task<EntryResponseDto> CreateClosingEntryAsync(Guid userId)
    {
        // Closes the month before the current one in Argentina: everything up to its last day
        var (year, month) = ArgentinaTime.CurrentPeriod(clock);
        var periodEnd = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc);
        var periodStart = periodEnd.AddMonths(-1);
        var closingDate = periodEnd.AddDays(-1);

        // A concurrent request waits on the lock and then sees the closing the first one
        // committed, so the month can't be closed twice.
        await using var tx = await db.Database.BeginTransactionAsync();
        await LockJournalAsync(userId);

        var alreadyClosed = await db.Entries
            .AnyAsync(e => e.UserId == userId && e.IsClosing && e.Date >= periodStart && e.Date < periodEnd);
        if (alreadyClosed)
            throw new ValidationException($"El período {closingDate:MM/yyyy} ya está cerrado.");

        // Result account balances as of the end of the period, not the current balance,
        // so movements dated after the period aren't swept into this closing
        var totals = await db.EntryLines
            .Where(el =>
                el.Entry.UserId == userId &&
                el.Entry.Date < periodEnd &&
                (el.Account.Nature == NatureType.Income || el.Account.Nature == NatureType.Expense))
            .GroupBy(el => new { el.AccountId, el.Account.Nature, el.Type })
            .Select(g => new { g.Key.AccountId, g.Key.Nature, g.Key.Type, Total = g.Sum(el => el.Amount) })
            .ToListAsync();

        var resultAccounts = totals
            .GroupBy(t => new { t.AccountId, t.Nature })
            .Select(g =>
            {
                bool isDebitNormal = DebitNormalNatures.Contains(g.Key.Nature);
                var balance = g.Sum(t => isDebitNormal == (t.Type == EntryLineType.Debit) ? t.Total : -t.Total);
                return new { g.Key.AccountId, g.Key.Nature, Balance = balance };
            })
            .Where(a => a.Balance != 0)
            .ToList();

        if (resultAccounts.Count == 0)
            throw new ValidationException("No hay resultados positivos o negativos para cerrar.");

        var entry = new Entry
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Title = $"Cierre de resultados {closingDate:MM/yyyy}",
            Description = "Cierre automático de cuentas de Resultado Positivo y Negativo a Resultados Anteriores.",
            Date = closingDate,
            IsClosing = true,
        };

        decimal netResult = 0;
        foreach (var account in resultAccounts)
        {
            bool isDebitNormal = DebitNormalNatures.Contains(account.Nature);
            var closingType = isDebitNormal == account.Balance > 0 ? EntryLineType.Credit : EntryLineType.Debit;

            entry.EntryLines.Add(new EntryLine { Id = Guid.NewGuid(), AccountId = account.AccountId, Amount = Math.Abs(account.Balance), Type = closingType, EntryId = entry.Id });

            netResult += account.Nature == NatureType.Income ? account.Balance : -account.Balance;
        }

        try
        {
            if (netResult != 0)
            {
                var retainedEarnings = await db.Accounts
                    .Where(a => a.UserId == userId && a.Nature == NatureType.Equity && a.Name == RetainedEarningsAccountName)
                    .FirstOrDefaultAsync();

                if (retainedEarnings == null)
                {
                    // Every account needs a rubro: this one goes in the rubro of its own name.
                    // Taken after the journal lock; the account service only takes this one,
                    // so the two can't deadlock.
                    await AccountLock.AcquireAsync(db, userId);
                    var lowered = RetainedEarningsAccountName.ToLower();
                    var group = await db.AccountGroups
                        .FirstOrDefaultAsync(g => g.UserId == userId && g.Nature == NatureType.Equity && g.Name.ToLower() == lowered);
                    if (group == null)
                    {
                        group = new AccountGroup { Id = Guid.NewGuid(), UserId = userId, Name = RetainedEarningsAccountName, Nature = NatureType.Equity };
                        db.AccountGroups.Add(group);
                    }
                    retainedEarnings = new Account { Id = Guid.NewGuid(), UserId = userId, Name = RetainedEarningsAccountName, Nature = NatureType.Equity, Balance = 0, GroupId = group.Id };
                    db.Accounts.Add(retainedEarnings);
                    await db.SaveChangesAsync();
                }

                var retainedEarningsType = netResult > 0 ? EntryLineType.Credit : EntryLineType.Debit;
                entry.EntryLines.Add(new EntryLine { Id = Guid.NewGuid(), AccountId = retainedEarnings.Id, Amount = Math.Abs(netResult), Type = retainedEarningsType, EntryId = entry.Id });
            }

            await ApplyBalanceDeltasAsync(entry.EntryLines, allowArchived: true);
            db.Entries.Add(entry);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            await tx.RollbackAsync();
            throw new ConflictException("Account balance was modified concurrently. Please retry.");
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }

        return new EntryResponseDto { Id = entry.Id, Date = entry.Date, IsClosing = entry.IsClosing, Title = entry.Title, Description = entry.Description, EntryLines = entry.EntryLines.Adapt<List<EntryLineResponseDto>>() };
    }

    // Also called for MCP input, which skips the DTO annotations.
    internal static void ValidateAmount(decimal amount)
    {
        if (amount <= 0)
            throw new ValidationException("Amount must be greater than 0.");
        Money.EnsureWithinLimit(amount);
        if (decimal.Round(amount, 2) != amount)
            throw new ValidationException("Amounts can't have more than 2 decimals.");
    }

    // A value outside the enum would count as one kind of line in the balance check and as
    // the other when updating balances, leaving the books out of balance.
    internal static void ValidateLineType(EntryLineType type)
    {
        if (!Enum.IsDefined(type))
            throw new ValidationException("Line type must be Debit or Credit.");
    }

    internal static DateTime ValidateDate(DateTimeOffset date)
    {
        var utc = DateTime.SpecifyKind(date.UtcDateTime, DateTimeKind.Utc);
        if (utc.Year is < Period.MinYear or > Period.MaxYear)
            throw new ValidationException($"The date must be between {Period.MinYear} and {Period.MaxYear}.");
        return utc;
    }
}
