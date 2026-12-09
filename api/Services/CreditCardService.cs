using api.Data;
using api.DTOs;
using api.Exceptions;
using api.Models;
using api.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace api.Services;

// The user's credit cards: when each statement is due and which account pays it.
public class CreditCardService(AppDbContext db, IEntryService entries) : ICreditCardService
{
    private const int MaxCards = 20;

    public async Task<List<CreditCardResponseDto>> GetCardsAsync(Guid userId) =>
        await db.CreditCards
            .Where(c => c.UserId == userId)
            .OrderBy(c => c.Name)
            .Select(ToDtoExpression)
            .ToListAsync();

    public async Task<CreditCardResponseDto> CreateCardAsync(Guid userId, CreditCardRequestDto request)
    {
        var name = await ValidateAsync(userId, request);

        // Under the account lock, so two creations can't both be the "first card".
        await using var tx = await db.Database.BeginTransactionAsync();
        await AccountLock.AcquireAsync(db, userId);

        var existing = await db.CreditCards.CountAsync(c => c.UserId == userId);
        if (existing >= MaxCards)
            throw new ValidationException($"No se pueden tener más de {MaxCards} tarjetas.");

        var card = new CreditCard
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = name,
            ClosingDay = request.ClosingDay,
            DueDay = request.DueDay,
            PaymentAccountId = request.PaymentAccountId,
            LiabilityAccountId = request.LiabilityAccountId
        };
        db.CreditCards.Add(card);
        await db.SaveChangesAsync();

        // The first card takes every item loaded before cards existed.
        if (existing == 0)
            await db.CardItems
                .Where(i => i.UserId == userId && i.CardId == null)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.CardId, card.Id));

        await tx.CommitAsync();
        return await GetDtoAsync(card.Id);
    }

    public async Task<CreditCardResponseDto> UpdateCardAsync(Guid userId, Guid cardId, CreditCardRequestDto request)
    {
        var card = await db.CreditCards.FirstOrDefaultAsync(c => c.Id == cardId && c.UserId == userId)
            ?? throw new NotFoundException("Tarjeta no encontrada.");
        card.Name = await ValidateAsync(userId, request);
        card.ClosingDay = request.ClosingDay;
        card.DueDay = request.DueDay;
        card.PaymentAccountId = request.PaymentAccountId;
        card.LiabilityAccountId = request.LiabilityAccountId;
        await db.SaveChangesAsync();
        return await GetDtoAsync(card.Id);
    }

    // Marks (or unmarks) a month's statement as paid, so the cash flow stops projecting it. A
    // payment booked against the card's liability account counts as paid without this.
    public async Task<CardStatementPaidResponseDto> SetStatementPaidAsync(Guid userId, Guid cardId, int year, int month, bool paid)
    {
        Period.Validate(year, month);
        if (!await db.CreditCards.AnyAsync(c => c.Id == cardId && c.UserId == userId))
            throw new NotFoundException("Tarjeta no encontrada.");

        var existing = db.CardStatementPayments.Where(p => p.CardId == cardId && p.UserId == userId && p.Year == year && p.Month == month);
        if (!paid)
        {
            if (await existing.AnyAsync(p => p.EntryId != null))
                throw new ConflictException("El pago de este resumen tiene un asiento: borrá el asiento para dejarlo pendiente.");
            await existing.ExecuteDeleteAsync();
        }
        else if (!await existing.AnyAsync())
        {
            db.CardStatementPayments.Add(new CardStatementPayment
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                CardId = cardId,
                Year = year,
                Month = month,
                CreatedAt = DateTime.UtcNow
            });
            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // Marked at the same time by another request: it's paid either way.
                db.ChangeTracker.Clear();
            }
        }
        return new CardStatementPaidResponseDto { CardId = cardId, Year = year, Month = month, Paid = paid };
    }

    private static readonly string[] MonthNames =
        ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];

    // Each card's statement for the month, with what its payment entry would debit.
    public async Task<List<CardStatementPaymentDto>> GetStatementPaymentsAsync(Guid userId, int year, int month)
    {
        Period.Validate(year, month);
        var cards = await db.CreditCards
            .Where(c => c.UserId == userId)
            .OrderBy(c => c.Name)
            .Select(c => new CardInfo(c.Id, c.Name, c.DueDay, c.PaymentAccountId, c.PaymentAccount.Name, c.LiabilityAccountId))
            .ToListAsync();
        if (cards.Count == 0)
            return [];

        var cardIds = cards.Select(c => c.Id).ToList();
        var items = await CardService.ActiveIn(db.CardItems, userId, CardService.MonthIndex(year, month))
            .Where(i => i.CardId != null && cardIds.Contains(i.CardId.Value))
            .GroupBy(i => new { i.CardId, AccountId = i.PersonId == null ? i.AccountId : null })
            .Select(g => new
            {
                CardId = g.Key.CardId!.Value,
                g.Key.AccountId,
                Total = g.Sum(i => i.Type == CardItemType.Credit ? -i.Amount : i.Amount)
            })
            .ToListAsync();
        var accountIds = items.Where(i => i.AccountId != null).Select(i => i.AccountId!.Value).Distinct().ToList();
        var accountNames = await db.Accounts
            .Where(a => a.UserId == userId && accountIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, a => a.Name);

        var payments = await db.CardStatementPayments
            .Where(p => p.UserId == userId && cardIds.Contains(p.CardId) && p.Year == year && p.Month == month)
            .Select(p => new { p.CardId, p.EntryId })
            .ToListAsync();

        var start = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc);
        var end = start.AddMonths(1);
        var liabilityIds = cards.Where(c => c.LiabilityAccountId != null).Select(c => c.LiabilityAccountId!.Value).ToList();
        var paidLiabilities = await db.EntryLines
            .Where(l => liabilityIds.Contains(l.AccountId) && l.Type == EntryLineType.Debit && l.Entry.UserId == userId &&
                        !l.Entry.IsClosing && l.Entry.Date >= start && l.Entry.Date < end)
            .Select(l => l.AccountId)
            .Distinct()
            .ToListAsync();

        return cards.Select(c =>
        {
            var cardItems = items.Where(i => i.CardId == c.Id).ToList();
            var payment = payments.FirstOrDefault(p => p.CardId == c.Id);
            var paidByLiability = c.LiabilityAccountId is { } l && paidLiabilities.Contains(l);
            return new CardStatementPaymentDto
            {
                CardId = c.Id,
                CardName = c.Name,
                Year = year,
                Month = month,
                DueDate = new DateOnly(year, month, Math.Min(c.DueDay, DateTime.DaysInMonth(year, month))),
                Total = cardItems.Sum(i => i.Total),
                PaymentAccountId = c.PaymentAccountId,
                PaymentAccountName = c.PaymentAccountName,
                LiabilityAccountId = c.LiabilityAccountId,
                Paid = payment != null || paidByLiability,
                PaidByLiability = paidByLiability,
                EntryId = payment?.EntryId,
                Lines = cardItems
                    .Where(i => i.AccountId != null && i.Total != 0m)
                    .Select(i => new CardStatementPaymentLineDto
                    {
                        AccountId = i.AccountId!.Value,
                        AccountName = accountNames.GetValueOrDefault(i.AccountId!.Value, ""),
                        Amount = i.Total
                    })
                    .OrderBy(i => i.AccountName)
                    .ToList(),
                Unassigned = cardItems.Where(i => i.AccountId == null).Sum(i => i.Total)
            };
        }).ToList();
    }

    // Books the payment of a month's statement: the payment account pays the total, the user's
    // items go to their expense accounts and the rest to the account picked for it. The
    // statement then counts as paid; deleting the entry makes it pending again.
    public async Task<CardStatementPaymentDto> RegisterPaymentAsync(Guid userId, Guid cardId, int year, int month, RegisterCardPaymentRequestDto request)
    {
        Period.Validate(year, month);
        if (!await db.CreditCards.AnyAsync(c => c.Id == cardId && c.UserId == userId))
            throw new NotFoundException("Tarjeta no encontrada.");

        // Two registrations of the same statement can't both create an entry.
        var lockKey = "card-payment:" + userId;
        await db.Database.OpenConnectionAsync();
        try
        {
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_lock(hashtextextended({lockKey}, 0))");
            try
            {
                return await RegisterPaymentLockedAsync(userId, cardId, year, month, request);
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

    private async Task<CardStatementPaymentDto> RegisterPaymentLockedAsync(Guid userId, Guid cardId, int year, int month, RegisterCardPaymentRequestDto request)
    {
        var statement = (await GetStatementPaymentsAsync(userId, year, month)).Single(s => s.CardId == cardId);
        if (statement.EntryId != null)
            throw new ConflictException("El pago de este resumen ya está registrado.");
        if (statement.PaidByLiability)
            throw new ConflictException("Este resumen ya figura pagado: hay un pago contra la cuenta de pasivo de la tarjeta en el mes.");
        if (statement.Total <= 0m)
            throw new ValidationException("El resumen no tiene saldo a pagar.");

        var paymentAccountId = request.PaymentAccountId ?? statement.PaymentAccountId;
        var payment = await db.Accounts
            .Where(a => a.Id == paymentAccountId && a.UserId == userId)
            .Select(a => new { a.Archived, a.Group.IsCash })
            .FirstOrDefaultAsync()
            ?? throw new ValidationException("La cuenta de pago no existe.");
        if (!payment.IsCash)
            throw new ValidationException("La cuenta de pago tiene que ser de un rubro de Disponibilidades.");
        if (payment.Archived)
            throw new ValidationException("La cuenta de pago está archivada.");

        var lines = statement.Lines
            .Select(l => (l.AccountId, l.Amount))
            .ToList();
        if (statement.Unassigned != 0m)
        {
            var unassignedId = request.UnassignedAccountId ?? statement.LiabilityAccountId
                ?? throw new ValidationException("Hay ítems sin cuenta o de otras personas: elegí a qué cuenta van.");
            var unassigned = await db.Accounts
                .Where(a => a.Id == unassignedId && a.UserId == userId)
                .Select(a => new { a.Archived })
                .FirstOrDefaultAsync()
                ?? throw new ValidationException("La cuenta para los ítems sin cuenta no existe.");
            if (unassigned.Archived)
                throw new ValidationException("La cuenta para los ítems sin cuenta está archivada.");
            if (unassignedId == paymentAccountId)
                throw new ValidationException("Los ítems sin cuenta no pueden ir a la misma cuenta con la que pagás.");
            lines.Add((unassignedId, statement.Unassigned));
        }
        if (lines.Any(l => l.AccountId == paymentAccountId))
            throw new ValidationException("La cuenta de pago no puede ser una de las cuentas de los ítems del resumen.");

        var entryLines = lines
            .GroupBy(l => l.AccountId)
            .Select(g => (AccountId: g.Key, Amount: g.Sum(l => l.Amount)))
            .Where(l => l.Amount != 0m)
            .Select(l => new EntryLineRequestDto
            {
                AccountId = l.AccountId,
                Amount = Math.Abs(l.Amount),
                Type = l.Amount > 0m ? EntryLineType.Debit : EntryLineType.Credit
            })
            .ToList();
        entryLines.Add(new EntryLineRequestDto { AccountId = paymentAccountId, Amount = statement.Total, Type = EntryLineType.Credit });

        var date = request.Date ?? statement.DueDate;
        var entry = await entries.CreateEntryAsync(userId, new PostEntryRequestDto
        {
            Title = $"Pago tarjeta {statement.CardName} – {MonthNames[month - 1]} {year}",
            Date = new DateTimeOffset(CashflowService.ToUtc(date)),
            EntryLines = entryLines
        });

        // A statement marked paid by hand keeps its record and gains the entry.
        var updated = await db.CardStatementPayments
            .Where(p => p.UserId == userId && p.CardId == cardId && p.Year == year && p.Month == month)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.EntryId, entry.Id));
        if (updated == 0)
        {
            db.CardStatementPayments.Add(new CardStatementPayment
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                CardId = cardId,
                Year = year,
                Month = month,
                CreatedAt = DateTime.UtcNow,
                EntryId = entry.Id
            });
            await db.SaveChangesAsync();
        }
        return (await GetStatementPaymentsAsync(userId, year, month)).Single(s => s.CardId == cardId);
    }

    private sealed record CardInfo(Guid Id, string Name, int DueDay, Guid PaymentAccountId, string PaymentAccountName, Guid? LiabilityAccountId);

    // Its items stay, without a card.
    public async Task<bool> DeleteCardAsync(Guid userId, Guid cardId)
    {
        var card = await db.CreditCards.FirstOrDefaultAsync(c => c.Id == cardId && c.UserId == userId);
        if (card == null)
            return false;
        db.CreditCards.Remove(card);
        await db.SaveChangesAsync();
        return true;
    }

    private async Task<string> ValidateAsync(Guid userId, CreditCardRequestDto request)
    {
        var name = request.Name?.Trim() ?? "";
        if (name.Length is < 1 or > 100)
            throw new ValidationException("El nombre es obligatorio y no puede superar los 100 caracteres.");
        if (request.ClosingDay is < 1 or > 31 || request.DueDay is < 1 or > 31)
            throw new ValidationException("Los días de cierre y de vencimiento tienen que estar entre 1 y 31.");

        // Another user's account counts as missing.
        var payment = await db.Accounts
            .Where(a => a.Id == request.PaymentAccountId && a.UserId == userId)
            .Select(a => new { a.Archived, a.Group.IsCash })
            .FirstOrDefaultAsync()
            ?? throw new ValidationException("La cuenta de pago no existe.");
        if (!payment.IsCash)
            throw new ValidationException("La cuenta de pago tiene que ser de un rubro de Disponibilidades.");
        if (payment.Archived)
            throw new ValidationException("La cuenta de pago está archivada.");

        if (request.LiabilityAccountId is { } liabilityId)
        {
            var liability = await db.Accounts
                .Where(a => a.Id == liabilityId && a.UserId == userId)
                .Select(a => new { a.Nature, a.Archived })
                .FirstOrDefaultAsync()
                ?? throw new ValidationException("La cuenta de pasivo no existe.");
            if (liability.Nature != NatureType.Liability)
                throw new ValidationException("La cuenta de la tarjeta tiene que ser de Pasivo.");
            if (liability.Archived)
                throw new ValidationException("La cuenta de pasivo está archivada.");
        }
        return name;
    }

    private Task<CreditCardResponseDto> GetDtoAsync(Guid cardId) =>
        db.CreditCards.Where(c => c.Id == cardId).Select(ToDtoExpression).SingleAsync();

    private static readonly System.Linq.Expressions.Expression<Func<CreditCard, CreditCardResponseDto>> ToDtoExpression = c => new CreditCardResponseDto
    {
        Id = c.Id,
        Name = c.Name,
        ClosingDay = c.ClosingDay,
        DueDay = c.DueDay,
        PaymentAccountId = c.PaymentAccountId,
        PaymentAccountName = c.PaymentAccount.Name,
        LiabilityAccountId = c.LiabilityAccountId,
        LiabilityAccountName = c.LiabilityAccount == null ? null : c.LiabilityAccount.Name
    };
}
