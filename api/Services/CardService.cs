using api.Data;
using api.DTOs;
using api.Exceptions;
using api.Models;
using api.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace api.Services;

public class CardService(AppDbContext db) : ICardService
{
    private const string OwnerName = "Yo";
    private const int MaxInstallments = 60;

    // Months are compared as a single index (year * 12 + month - 1) so that
    // "active in month M" is a simple range check that EF can translate.
    internal static int MonthIndex(int year, int month) => year * 12 + month - 1;

    // Purchases still charged in `monthIndex` or later: installments not yet paid off, and
    // recurring charges without an end or ending then or after. Its future start doesn't
    // matter: a purchase that hasn't started yet will still charge. Archiving an account
    // checks this, so no running purchase points at a frozen account.
    internal static IQueryable<CardItem> RunningFrom(IQueryable<CardItem> items, int monthIndex) =>
        items.Where(i => i.IsRecurring
            ? i.EndYear == null || i.EndYear * 12 + i.EndMonth - 1 >= monthIndex
            : i.StartYear * 12 + i.StartMonth - 1 + i.Installments - 1 >= monthIndex);

    private IQueryable<CardItem> ActiveIn(Guid userId, int monthIndex) => ActiveIn(db.CardItems, userId, monthIndex);

    // The items on the statement of `monthIndex`: started by then and not yet paid off or ended.
    internal static IQueryable<CardItem> ActiveIn(IQueryable<CardItem> items, Guid userId, int monthIndex) =>
        items.Where(i =>
            i.UserId == userId &&
            i.StartYear * 12 + i.StartMonth - 1 <= monthIndex &&
            (i.IsRecurring
                ? i.EndYear == null || i.EndYear * 12 + i.EndMonth - 1 >= monthIndex
                : i.StartYear * 12 + i.StartMonth - 1 + i.Installments > monthIndex));

    public async Task<CardStatementDto> GetStatementAsync(Guid userId, int year, int month, Guid? cardId = null)
    {
        Period.Validate(year, month);
        var index = MonthIndex(year, month);

        var query = ActiveIn(userId, index);
        if (cardId is { } id)
            query = query.Where(i => i.CardId == id);
        var items = await query
            .Include(i => i.Account)
            .Include(i => i.Card)
            .Include(i => i.Person)
            .OrderBy(i => i.Person == null ? "" : i.Person.Name)
            .ThenBy(i => i.Type)
            .ThenBy(i => i.Name)
            .ToListAsync();

        var people = items
            .GroupBy(i => i.PersonId)
            .Select(g =>
            {
                var expenses = g.Where(i => i.Type == CardItemType.Expense).Sum(i => i.Amount);
                var taxes = g.Where(i => i.Type == CardItemType.Tax).Sum(i => i.Amount);
                var credits = g.Where(i => i.Type == CardItemType.Credit).Sum(i => i.Amount);
                return new CardPersonTotalDto
                {
                    PersonId = g.Key,
                    PersonName = g.First().Person?.Name ?? OwnerName,
                    Expenses = expenses,
                    Taxes = taxes,
                    Credits = credits,
                    Total = expenses + taxes - credits
                };
            })
            .OrderBy(p => p.PersonId != null)
            .ThenBy(p => p.PersonName)
            .ToList();

        return new CardStatementDto
        {
            Year = year,
            Month = month,
            Items = items.Select(i => ToDto(i, index)).ToList(),
            People = people,
            Total = people.Sum(p => p.Total)
        };
    }

    public async Task<CardUpcomingDto> GetUpcomingAsync(Guid userId, int year, int month)
    {
        Period.Validate(year, month);
        var index = MonthIndex(year, month);

        // Purchases still running after this month. Recurring items have no fixed end,
        // so they aren't part of what's committed.
        var items = await db.CardItems
            .Where(i => i.UserId == userId && !i.IsRecurring && i.StartYear * 12 + i.StartMonth - 1 + i.Installments - 1 > index)
            .Include(i => i.Person)
            .ToListAsync();

        var perMonth = new SortedDictionary<int, decimal>();
        var perPerson = new Dictionary<Guid, (string Name, decimal Total)>();
        decimal ownTotal = 0m;

        foreach (var item in items)
        {
            var start = MonthIndex(item.StartYear, item.StartMonth);
            var end = start + item.Installments - 1;
            var sign = item.Type == CardItemType.Credit ? -1 : 1;
            for (var m = Math.Max(start, index + 1); m <= end; m++)
            {
                var amount = sign * item.Amount;
                perMonth[m] = perMonth.GetValueOrDefault(m) + amount;
                if (item.PersonId is { } personId)
                {
                    var current = perPerson.GetValueOrDefault(personId, (item.Person!.Name, 0m));
                    perPerson[personId] = (current.Item1, current.Item2 + amount);
                }
                else
                {
                    ownTotal += amount;
                }
            }
        }

        var people = new List<CardUpcomingPersonDto>();
        if (ownTotal != 0m)
            people.Add(new CardUpcomingPersonDto { PersonId = null, PersonName = OwnerName, Total = ownTotal });
        people.AddRange(perPerson
            .OrderBy(p => p.Value.Name)
            .Select(p => new CardUpcomingPersonDto { PersonId = p.Key, PersonName = p.Value.Name, Total = p.Value.Total }));

        return new CardUpcomingDto
        {
            Total = perMonth.Values.Sum(),
            People = people,
            Months = perMonth.Select(m => new MonthlyAmountDto
            {
                Year = m.Key / 12,
                Month = m.Key % 12 + 1,
                Amount = m.Value
            }).ToList()
        };
    }

    public async Task<CardItemResponseDto> CreateItemAsync(Guid userId, CardItemRequestDto request)
    {
        await ValidateItemAsync(userId, request);
        var item = NewItem(userId, request);
        item.CardId = await ResolveCardIdAsync(userId, request.CardId, null);
        db.CardItems.Add(item);
        await db.SaveChangesAsync();

        return await LoadDtoAsync(item.Id, MonthIndex(request.Year, request.Month));
    }

    public async Task<CardItemResponseDto> UpdateItemAsync(Guid userId, Guid itemId, CardItemRequestDto request)
    {
        var item = await db.CardItems.FirstOrDefaultAsync(i => i.Id == itemId && i.UserId == userId)
            ?? throw new NotFoundException("Card item not found.");

        await ValidateItemAsync(userId, request);
        var index = MonthIndex(request.Year, request.Month);

        // Split a recurring item: it ends the month before, and a new one carries the
        // changes from this month on, so earlier statements keep their amounts.
        if (request.FromThisMonth && item.IsRecurring && MonthIndex(item.StartYear, item.StartMonth) < index)
        {
            EnsureStillCharged(item, index);
            var next = NewItem(userId, request);
            next.CardId = await ResolveCardIdAsync(userId, request.CardId, item.CardId);
            if (next.IsRecurring)
            {
                next.EndYear = item.EndYear;
                next.EndMonth = item.EndMonth;
            }
            (item.EndYear, item.EndMonth) = FromIndex(index - 1);
            db.CardItems.Add(next);
            await db.SaveChangesAsync();
            return await LoadDtoAsync(next.Id, index);
        }

        // A recurring item edited in every month keeps its original start.
        var (startYear, startMonth) = request.IsRecurring && item.IsRecurring
            ? (item.StartYear, item.StartMonth)
            : StartPeriod(request);

        item.Name = request.Name.Trim();
        item.Amount = request.Amount;
        item.Type = request.Type;
        item.AccountId = request.AccountId;
        item.PersonId = request.PersonId;
        item.CardId = await ResolveCardIdAsync(userId, request.CardId, item.CardId);
        item.StartYear = startYear;
        item.StartMonth = startMonth;
        item.Installments = request.Installments;
        if (!request.IsRecurring)
            (item.EndYear, item.EndMonth) = ((int?)null, (int?)null);
        item.IsRecurring = request.IsRecurring;
        await db.SaveChangesAsync();

        return await LoadDtoAsync(item.Id, index);
    }

    public async Task DeleteItemAsync(Guid userId, Guid itemId, int? fromYear = null, int? fromMonth = null)
    {
        var item = await db.CardItems.FirstOrDefaultAsync(i => i.Id == itemId && i.UserId == userId)
            ?? throw new NotFoundException("Card item not found.");

        if (fromYear is { } year && fromMonth is { } month && item.IsRecurring)
        {
            Period.Validate(year, month);
            var index = MonthIndex(year, month);
            // Stop charging from this month on; earlier months keep it.
            if (MonthIndex(item.StartYear, item.StartMonth) < index)
            {
                EnsureStillCharged(item, index);
                (item.EndYear, item.EndMonth) = FromIndex(index - 1);
                await db.SaveChangesAsync();
                return;
            }
        }

        db.CardItems.Remove(item);
        await db.SaveChangesAsync();
    }

    public async Task<List<PersonDto>> GetPeopleAsync(Guid userId)
    {
        return await db.People
            .Where(p => p.UserId == userId)
            .OrderBy(p => p.Name)
            .Select(p => new PersonDto { Id = p.Id, Name = p.Name })
            .ToListAsync();
    }

    public async Task<PersonDto> CreatePersonAsync(Guid userId, CreatePersonRequestDto request)
    {
        var name = request.Name?.Trim() ?? "";
        if (name.Length == 0)
            throw new ValidationException("El nombre es obligatorio.");
        if (name.Length > 100)
            throw new ValidationException("El nombre no puede superar los 100 caracteres.");
        if (string.Equals(name, OwnerName, StringComparison.OrdinalIgnoreCase))
            throw new ValidationException($"\"{OwnerName}\" está reservado para tus propios gastos.");

        const string duplicate = "Ya existe una persona con ese nombre.";
        var lower = name.ToLower();
        if (await db.People.AnyAsync(p => p.UserId == userId && p.Name.ToLower() == lower))
            throw new ConflictException(duplicate);

        var person = new Person { Id = Guid.NewGuid(), UserId = userId, Name = name };
        db.People.Add(person);
        try
        {
            await db.SaveChangesAsync();
        }
        // Two requests at once can both pass the check above; the unique index on
        // (user_id, lower(name)) lets only one of them in.
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new ConflictException(duplicate);
        }
        return new PersonDto { Id = person.Id, Name = person.Name };
    }

    public async Task DeletePersonAsync(Guid userId, Guid personId)
    {
        var person = await db.People.FirstOrDefaultAsync(p => p.Id == personId && p.UserId == userId)
            ?? throw new NotFoundException("Person not found.");
        if (await db.CardItems.AnyAsync(i => i.PersonId == personId))
            throw new ConflictException("La persona tiene gastos cargados.");

        db.People.Remove(person);
        await db.SaveChangesAsync();
    }


    private async Task ValidateItemAsync(Guid userId, CardItemRequestDto request)
    {
        Period.Validate(request.Year, request.Month);

        if (string.IsNullOrWhiteSpace(request.Name))
            throw new ValidationException("El nombre es obligatorio.");
        if (request.Name.Trim().Length > 200)
            throw new ValidationException("El nombre no puede superar los 200 caracteres.");
        if (request.Amount <= 0)
            throw new ValidationException("El monto debe ser mayor a cero.");
        Money.EnsureWithinLimit(request.Amount);
        if (decimal.Round(request.Amount, 2) != request.Amount)
            throw new ValidationException("El monto no puede tener más de 2 decimales.");
        if (!Enum.IsDefined(request.Type))
            throw new ValidationException("El tipo tiene que ser Expense, Tax o Credit.");
        if (request.Installments < 1 || request.Installments > MaxInstallments)
            throw new ValidationException($"Las cuotas deben estar entre 1 y {MaxInstallments}.");
        if (request.CurrentInstallment < 1 || request.CurrentInstallment > request.Installments)
            throw new ValidationException("La cuota actual debe estar entre 1 y el total de cuotas.");
        if (request.Type != CardItemType.Expense && request.Installments != 1)
            throw new ValidationException("Solo los gastos pueden ser en cuotas.");
        if (request.IsRecurring && request.Type != CardItemType.Expense)
            throw new ValidationException("Solo los gastos pueden ser recurrentes.");
        if (request.IsRecurring && request.Installments != 1)
            throw new ValidationException("Un gasto recurrente no puede ser en cuotas.");

        if (request.AccountId is { } accountId)
        {
            var account = await db.Accounts.FirstOrDefaultAsync(a => a.Id == accountId && a.UserId == userId)
                ?? throw new ValidationException("La cuenta no existe.");
            AccountService.EnsureAccountsActive([account]);
        }

        if (request.PersonId is { } personId &&
            !await db.People.AnyAsync(p => p.Id == personId && p.UserId == userId))
            throw new ValidationException("La persona no existe.");
    }

    // The card an item goes to. Without one in the request it keeps its current card, or a new
    // item goes to the user's only card when there's exactly one.
    private async Task<Guid?> ResolveCardIdAsync(Guid userId, Guid? requested, Guid? current)
    {
        if (requested is { } cardId)
        {
            if (!await db.CreditCards.AnyAsync(c => c.Id == cardId && c.UserId == userId))
                throw new ValidationException("La tarjeta no existe.");
            return cardId;
        }
        if (current is not null)
            return current;
        var cards = await db.CreditCards.Where(c => c.UserId == userId).Select(c => c.Id).Take(2).ToListAsync();
        return cards.Count == 1 ? cards[0] : null;
    }

    // First month of the purchase, counting back from the installment shown on the statement.
    // A recurring item starts in the statement where it's loaded.
    private static (int Year, int Month) StartPeriod(CardItemRequestDto request)
    {
        var current = request.IsRecurring ? 1 : request.CurrentInstallment;
        return FromIndex(MonthIndex(request.Year, request.Month) - (current - 1));
    }

    private static (int Year, int Month) FromIndex(int index) => (index / 12, index % 12 + 1);

    // Cutting a recurring item "from this month on" sets its end to the month before. If it
    // had already ended earlier, that would move the end later and charge it again in months
    // where it no longer appeared, so the month has to be one where it's still charged.
    // Then month - 1 is always before the current end: the end only ever moves earlier.
    private static void EnsureStillCharged(CardItem item, int monthIndex)
    {
        if (item.EndYear is { } endYear && item.EndMonth is { } endMonth && MonthIndex(endYear, endMonth) < monthIndex)
            throw new ValidationException("Ese gasto recurrente ya no se cobra en ese mes.");
    }

    private static CardItem NewItem(Guid userId, CardItemRequestDto request)
    {
        var (startYear, startMonth) = StartPeriod(request);
        return new CardItem
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = request.Name.Trim(),
            Amount = request.Amount,
            Type = request.Type,
            AccountId = request.AccountId,
            PersonId = request.PersonId,
            StartYear = startYear,
            StartMonth = startMonth,
            Installments = request.Installments,
            IsRecurring = request.IsRecurring
        };
    }

    private async Task<CardItemResponseDto> LoadDtoAsync(Guid itemId, int monthIndex)
    {
        var item = await db.CardItems
            .Include(i => i.Account)
            .Include(i => i.Person)
            .Include(i => i.Card)
            .FirstAsync(i => i.Id == itemId);
        return ToDto(item, monthIndex);
    }

    private static CardItemResponseDto ToDto(CardItem item, int monthIndex) => new()
    {
        Id = item.Id,
        Name = item.Name,
        Amount = item.Amount,
        Type = item.Type,
        AccountId = item.AccountId,
        AccountName = item.Account?.Name,
        PersonId = item.PersonId,
        PersonName = item.Person?.Name ?? OwnerName,
        CardId = item.CardId,
        CardName = item.Card?.Name,
        InstallmentNumber = monthIndex - MonthIndex(item.StartYear, item.StartMonth) + 1,
        Installments = item.Installments,
        IsRecurring = item.IsRecurring,
        StartYear = item.StartYear,
        StartMonth = item.StartMonth
    };
}
