using api.Data;
using api.DTOs;
using api.Exceptions;
using api.Models;
using api.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace api.Services;

// One-off cash movements the budget doesn't cover. Pending ones are projected on their date;
// confirming one books it as a journal entry, which then counts as real.
public class CashflowEventService(AppDbContext db, IEntryService entries) : ICashflowEventService
{
    private const int MaxTitleLength = 200;

    public async Task<List<CashflowEventResponseDto>> GetEventsAsync(Guid userId, int year, int month)
    {
        Period.Validate(year, month);
        var start = new DateOnly(year, month, 1);
        var end = start.AddMonths(1);
        return await db.CashflowEvents
            .Where(e => e.UserId == userId && e.Date >= start && e.Date < end)
            .OrderBy(e => e.Date).ThenBy(e => e.Title)
            .Select(ToDtoExpression)
            .ToListAsync();
    }

    public async Task<CashflowEventResponseDto> CreateEventAsync(Guid userId, CashflowEventRequestDto request)
    {
        var title = await ValidateAsync(userId, request);
        var cashflowEvent = new CashflowEvent
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Date = request.Date,
            Title = title,
            Amount = request.Amount,
            Type = request.Type,
            AccountId = request.AccountId,
            CounterpartAccountId = request.CounterpartAccountId,
            Repeats = request.Repeats
        };
        db.CashflowEvents.Add(cashflowEvent);
        await db.SaveChangesAsync();
        return await GetDtoAsync(cashflowEvent.Id);
    }

    public async Task<CashflowEventResponseDto> UpdateEventAsync(Guid userId, Guid eventId, CashflowEventRequestDto request)
    {
        var cashflowEvent = await FindAsync(userId, eventId);
        if (cashflowEvent.EntryId != null)
            throw new ConflictException("El evento ya está confirmado: editá el asiento, o borralo para volver a dejar el evento pendiente.");

        cashflowEvent.Title = await ValidateAsync(userId, request);
        cashflowEvent.Date = request.Date;
        cashflowEvent.Amount = request.Amount;
        cashflowEvent.Type = request.Type;
        cashflowEvent.AccountId = request.AccountId;
        cashflowEvent.CounterpartAccountId = request.CounterpartAccountId;
        cashflowEvent.Repeats = request.Repeats;
        await db.SaveChangesAsync();
        return await GetDtoAsync(cashflowEvent.Id);
    }

    // A confirmed event's entry stays.
    public async Task<bool> DeleteEventAsync(Guid userId, Guid eventId)
    {
        var cashflowEvent = await db.CashflowEvents.FirstOrDefaultAsync(e => e.Id == eventId && e.UserId == userId);
        if (cashflowEvent == null)
            return false;
        db.CashflowEvents.Remove(cashflowEvent);
        await db.SaveChangesAsync();
        return true;
    }

    // Books the event as a journal entry between its cash account and the counterpart. The entry
    // goes through EntryService, with every rule an entry has (closed months, archived accounts).
    // EntryService runs its own transaction, so confirmations of one user are serialized with a
    // session lock held on this connection: two at once can't both book the event.
    public async Task<CashflowEventResponseDto> ConfirmEventAsync(Guid userId, Guid eventId, ConfirmCashflowEventRequestDto request)
    {
        var lockKey = "cashflow-confirm:" + userId;
        await db.Database.OpenConnectionAsync();
        try
        {
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_lock(hashtextextended({lockKey}, 0))");
            try
            {
                return await ConfirmLockedAsync(userId, eventId, request);
            }
            finally
            {
                await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_unlock(hashtextextended({lockKey}, 0))");
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private async Task<CashflowEventResponseDto> ConfirmLockedAsync(Guid userId, Guid eventId, ConfirmCashflowEventRequestDto request)
    {
        var cashflowEvent = await db.CashflowEvents.AsNoTracking().FirstOrDefaultAsync(e => e.Id == eventId && e.UserId == userId)
            ?? throw new NotFoundException("Evento no encontrado.");
        if (cashflowEvent.EntryId != null)
            throw new ConflictException("El evento ya está confirmado.");

        var counterpartId = request.CounterpartAccountId ?? cashflowEvent.CounterpartAccountId
            ?? throw new ValidationException("Elegí la cuenta de contrapartida (ingreso, gasto, deudor...) para registrar el asiento.");
        await ValidateCounterpartAsync(userId, counterpartId, cashflowEvent.AccountId);
        var date = request.Date ?? cashflowEvent.Date;

        var (debit, credit) = cashflowEvent.Type == CashflowEventType.Inflow
            ? (cashflowEvent.AccountId, counterpartId)
            : (counterpartId, cashflowEvent.AccountId);
        var entry = await entries.CreateEntryAsync(userId, new PostEntryRequestDto
        {
            Title = cashflowEvent.Title,
            Date = new DateTimeOffset(CashflowService.ToUtc(date)),
            EntryLines =
            [
                new EntryLineRequestDto { AccountId = debit, Amount = cashflowEvent.Amount, Type = EntryLineType.Debit },
                new EntryLineRequestDto { AccountId = credit, Amount = cashflowEvent.Amount, Type = EntryLineType.Credit }
            ]
        });

        await db.CashflowEvents
            .Where(e => e.Id == cashflowEvent.Id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(e => e.EntryId, entry.Id)
                .SetProperty(e => e.CounterpartAccountId, counterpartId));
        return await GetDtoAsync(cashflowEvent.Id);
    }

    // Copies the previous month's repeating events into year/month, on the same day. Events with
    // the same title already in the month are skipped, so running it twice copies nothing new.
    public async Task<List<CashflowEventResponseDto>> ReplicatePreviousMonthAsync(Guid userId, int year, int month)
    {
        Period.Validate(year, month);
        var start = new DateOnly(year, month, 1);
        var end = start.AddMonths(1);
        var previousStart = start.AddMonths(-1);

        var repeating = await db.CashflowEvents
            .Where(e => e.UserId == userId && e.Repeats && e.Date >= previousStart && e.Date < start)
            .OrderBy(e => e.Date)
            .ToListAsync();
        if (repeating.Count == 0)
            throw new ValidationException("No hay eventos que se repitan en el mes anterior.");

        var existing = (await db.CashflowEvents
                .Where(e => e.UserId == userId && e.Date >= start && e.Date < end)
                .Select(e => e.Title)
                .ToListAsync())
            .Select(t => t.ToLowerInvariant())
            .ToHashSet();

        var daysInMonth = DateTime.DaysInMonth(year, month);
        var copies = repeating
            .Where(e => existing.Add(e.Title.ToLowerInvariant()))
            .Select(e => new CashflowEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                Date = new DateOnly(year, month, Math.Min(e.Date.Day, daysInMonth)),
                Title = e.Title,
                Amount = e.Amount,
                Type = e.Type,
                AccountId = e.AccountId,
                CounterpartAccountId = e.CounterpartAccountId,
                Repeats = true
            })
            .ToList();
        if (copies.Count == 0)
            throw new ValidationException("Los eventos del mes anterior ya están cargados en este mes.");

        db.CashflowEvents.AddRange(copies);
        await db.SaveChangesAsync();
        var ids = copies.Select(c => c.Id).ToList();
        return await db.CashflowEvents
            .Where(e => ids.Contains(e.Id))
            .OrderBy(e => e.Date).ThenBy(e => e.Title)
            .Select(ToDtoExpression)
            .ToListAsync();
    }

    private async Task<CashflowEvent> FindAsync(Guid userId, Guid eventId) =>
        await db.CashflowEvents.FirstOrDefaultAsync(e => e.Id == eventId && e.UserId == userId)
            ?? throw new NotFoundException("Evento no encontrado.");

    private async Task<string> ValidateAsync(Guid userId, CashflowEventRequestDto request)
    {
        var title = request.Title?.Trim() ?? "";
        if (title.Length is < 1 or > MaxTitleLength)
            throw new ValidationException($"El título es obligatorio y no puede superar los {MaxTitleLength} caracteres.");
        if (request.Date.Year is < Period.MinYear or > Period.MaxYear)
            throw new ValidationException($"La fecha tiene que estar entre {Period.MinYear} y {Period.MaxYear}.");
        if (request.Amount <= 0m)
            throw new ValidationException("El monto debe ser mayor a cero.");
        Money.EnsureWithinLimit(request.Amount);
        if (decimal.Round(request.Amount, 2) != request.Amount)
            throw new ValidationException("El monto no puede tener más de 2 decimales.");
        if (!Enum.IsDefined(request.Type))
            throw new ValidationException("El tipo tiene que ser Inflow o Outflow.");

        // Another user's account counts as missing.
        var account = await db.Accounts
            .Where(a => a.Id == request.AccountId && a.UserId == userId)
            .Select(a => new { a.Archived, a.Group.IsCash })
            .FirstOrDefaultAsync()
            ?? throw new ValidationException("La cuenta no existe.");
        if (!account.IsCash)
            throw new ValidationException("La cuenta tiene que ser de un rubro de Disponibilidades.");
        if (account.Archived)
            throw new ValidationException("La cuenta está archivada.");

        if (request.CounterpartAccountId is { } counterpartId)
            await ValidateCounterpartAsync(userId, counterpartId, request.AccountId);
        return title;
    }

    private async Task ValidateCounterpartAsync(Guid userId, Guid counterpartId, Guid accountId)
    {
        var counterpart = await db.Accounts
            .Where(a => a.Id == counterpartId && a.UserId == userId)
            .Select(a => new { a.Archived, a.Group.IsCash })
            .FirstOrDefaultAsync()
            ?? throw new ValidationException("La cuenta de contrapartida no existe.");
        // Between two cash accounts it's a transfer: it doesn't change the cash available.
        if (counterpartId == accountId || counterpart.IsCash)
            throw new ValidationException("La contrapartida no puede ser una cuenta de Disponibilidades.");
        if (counterpart.Archived)
            throw new ValidationException("La cuenta de contrapartida está archivada.");
    }

    private Task<CashflowEventResponseDto> GetDtoAsync(Guid eventId) =>
        db.CashflowEvents.Where(e => e.Id == eventId).Select(ToDtoExpression).SingleAsync();

    private static readonly System.Linq.Expressions.Expression<Func<CashflowEvent, CashflowEventResponseDto>> ToDtoExpression = e => new CashflowEventResponseDto
    {
        Id = e.Id,
        Date = e.Date,
        Title = e.Title,
        Amount = e.Amount,
        Type = e.Type,
        AccountId = e.AccountId,
        AccountName = e.Account.Name,
        CounterpartAccountId = e.CounterpartAccountId,
        CounterpartAccountName = e.CounterpartAccount == null ? null : e.CounterpartAccount.Name,
        Repeats = e.Repeats,
        Confirmed = e.EntryId != null,
        EntryId = e.EntryId
    };
}
