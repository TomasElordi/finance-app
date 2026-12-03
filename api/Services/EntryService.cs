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
    private const string RetainedEarningsAccountName = "Resultados Anteriores";
    private const string ClosingLockPrefix = "close-month:";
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

    private async Task ApplyBalanceDeltasAsync(IEnumerable<EntryLine> lines, bool reverse = false)
    {
        var accountIds = lines.Select(l => l.AccountId).Distinct().ToList();
        var accounts = await db.Accounts
            .Where(a => accountIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id);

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

        return new EntryResponseDto { Id = entry.Id, Date = entry.Date, Title = entry.Title, Description = entry.Description, EntryLines = entry.EntryLines.Adapt<List<EntryLineResponseDto>>() };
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
            await ApplyBalanceDeltasAsync(entry.EntryLines, reverse: true);
            await ApplyBalanceDeltasAsync(newLines);

            entry.Title = dto.Title;
            entry.Description = dto.Description;
            entry.Date = ValidateDate(dto.Date);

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

        return new EntryResponseDto { Id = entry.Id, Date = entry.Date, Title = entry.Title, Description = entry.Description, EntryLines = newLines.Adapt<List<EntryLineResponseDto>>() };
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

        // Closings of the same user run one at a time: the lock is held until the transaction
        // ends, so a concurrent request waits here and then sees the closing the first one
        // committed. Without it both could pass the check below and close the month twice.
        // Every early throw below disposes the transaction, which rolls back and releases the lock.
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({ClosingLockPrefix + userId}, 0))");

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
                    retainedEarnings = new Account { Id = Guid.NewGuid(), UserId = userId, Name = RetainedEarningsAccountName, Nature = NatureType.Equity, Balance = 0 };
                    db.Accounts.Add(retainedEarnings);
                    await db.SaveChangesAsync();
                }

                var retainedEarningsType = netResult > 0 ? EntryLineType.Credit : EntryLineType.Debit;
                entry.EntryLines.Add(new EntryLine { Id = Guid.NewGuid(), AccountId = retainedEarnings.Id, Amount = Math.Abs(netResult), Type = retainedEarningsType, EntryId = entry.Id });
            }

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

        return new EntryResponseDto { Id = entry.Id, Date = entry.Date, Title = entry.Title, Description = entry.Description, EntryLines = entry.EntryLines.Adapt<List<EntryLineResponseDto>>() };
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
