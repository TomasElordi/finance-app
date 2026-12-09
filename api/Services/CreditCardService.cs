using api.Data;
using api.DTOs;
using api.Exceptions;
using api.Models;
using api.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace api.Services;

// The user's credit cards: when each statement is due and which account pays it.
public class CreditCardService(AppDbContext db) : ICreditCardService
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
            await existing.ExecuteDeleteAsync();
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
