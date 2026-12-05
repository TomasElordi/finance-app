using api.Data;
using api.DTOs;
using api.Exceptions;
using api.Models;
using api.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace api.Services;

public class BudgetService(AppDbContext db) : IBudgetService
{
    public async Task<List<BudgetResponseDto>> GetBudgetsAsync(Guid userId, int year, int month)
    {
        Period.Validate(year, month);
        return await db.Budgets
            .Where(b => b.UserId == userId && b.Year == year && b.Month == month)
            .Select(b => new BudgetResponseDto
            {
                Id = b.Id,
                GroupId = b.GroupId,
                GroupName = b.Group.Name,
                Year = b.Year,
                Month = b.Month,
                Amount = b.Amount
            })
            .ToListAsync();
    }

    // One row per expense rubro and month; more than this in one request isn't a real budget.
    private const int MaxBudgetItems = 500;

    public async Task<List<BudgetResponseDto>> UpsertBudgetsAsync(Guid userId, List<UpsertBudgetRequestDto> items)
    {
        ValidateItems(items);

        await using var tx = await db.Database.BeginTransactionAsync();
        await LockBudgetsAsync(userId);
        var results = await SaveItemsAsync(userId, items);
        await tx.CommitAsync();
        return results;
    }

    private static void ValidateItems(List<UpsertBudgetRequestDto> items)
    {
        if (items.Count == 0)
            throw new ValidationException("At least one budget item is required.");
        if (items.Count > MaxBudgetItems)
            throw new ValidationException($"Too many budget items (max {MaxBudgetItems}).");
        foreach (var item in items)
        {
            Period.Validate(item.Year, item.Month);
            if (item.Amount < 0)
                throw new ValidationException("Budget amount can't be negative.");
            Money.EnsureWithinLimit(item.Amount);
        }
        if (items.GroupBy(i => (i.GroupId, i.Year, i.Month)).Any(g => g.Count() > 1))
            throw new ValidationException("Each rubro can appear only once per period.");
    }

    private Task LockBudgetsAsync(Guid userId) => BudgetLock.AcquireAsync(db, userId);

    // Inserts or updates every item with one SaveChanges, so a request is saved whole or not at
    // all. Runs inside the caller's transaction and budget lock.
    private async Task<List<BudgetResponseDto>> SaveItemsAsync(Guid userId, List<UpsertBudgetRequestDto> items)
    {
        var groupIds = items.Select(i => i.GroupId).Distinct().ToList();

        // Another user's rubro counts as invalid, like an unknown one.
        var groups = await db.AccountGroups
            .Where(g => g.UserId == userId && groupIds.Contains(g.Id) && g.Nature == NatureType.Expense)
            .Select(g => new { g.Id, g.Name, g.Archived })
            .ToListAsync();

        if (groups.Count != groupIds.Count)
            throw new ValidationException("One or more rubros are invalid or not of Expense type.");
        // Its past months stay as they are; it takes no new or changed budgets until unarchived.
        if (groups.FirstOrDefault(g => g.Archived) is { } archived)
            throw new ValidationException($"The rubro \"{archived.Name}\" is archived. Unarchive it to budget it.");
        var groupNames = groups.ToDictionary(g => g.Id, g => g.Name);

        var periods = items.Select(i => i.Year * 100 + i.Month).Distinct().ToList();
        var existing = await db.Budgets
            .Where(b => b.UserId == userId && groupIds.Contains(b.GroupId) && periods.Contains(b.Year * 100 + b.Month))
            .ToDictionaryAsync(b => (b.GroupId, b.Year, b.Month));

        var saved = new List<Budget>(items.Count);
        foreach (var item in items)
        {
            if (existing.TryGetValue((item.GroupId, item.Year, item.Month), out var budget))
            {
                budget.Amount = item.Amount;
            }
            else
            {
                budget = new Budget
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    GroupId = item.GroupId,
                    Year = item.Year,
                    Month = item.Month,
                    Amount = item.Amount
                };
                db.Budgets.Add(budget);
            }
            saved.Add(budget);
        }
        await db.SaveChangesAsync();

        return saved.Select(b => new BudgetResponseDto
        {
            Id = b.Id,
            GroupId = b.GroupId,
            GroupName = groupNames[b.GroupId],
            Year = b.Year,
            Month = b.Month,
            Amount = b.Amount
        }).ToList();
    }

    public async Task<bool> DeleteBudgetAsync(Guid userId, Guid budgetId)
    {
        // Another user's budget is reported as missing, so ids can't be probed.
        var budget = await db.Budgets.FirstOrDefaultAsync(b => b.Id == budgetId && b.UserId == userId);
        if (budget == null)
            return false;

        db.Budgets.Remove(budget);
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<List<BudgetSummaryItemDto>> GetPeriodSummaryAsync(Guid userId, int year, int month)
    {
        Period.Validate(year, month);
        var periodStart = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc);
        var periodEnd = periodStart.AddMonths(1);

        var budgets = await db.Budgets
            .Where(b => b.UserId == userId && b.Year == year && b.Month == month)
            .Select(b => new { b.GroupId, GroupName = b.Group.Name, b.Amount })
            .ToListAsync();

        var groupIds = budgets.Select(b => b.GroupId).ToList();

        // Net spending per account of the budgeted rubros: debits minus credits (refunds), the
        // same figure the income statement shows.
        var actuals = await db.EntryLines
            .Where(el =>
                groupIds.Contains(el.Account.GroupId) &&
                el.Entry.UserId == userId &&
                !el.Entry.IsClosing &&
                el.Entry.Date >= periodStart &&
                el.Entry.Date < periodEnd)
            .GroupBy(el => new { el.AccountId, el.Account.Name, el.Account.GroupId })
            .Select(g => new { g.Key.AccountId, g.Key.Name, g.Key.GroupId, Total = g.Sum(el => el.Type == EntryLineType.Debit ? el.Amount : -el.Amount) })
            .ToListAsync();

        return budgets.Select(b =>
        {
            var accounts = actuals
                .Where(a => a.GroupId == b.GroupId)
                .OrderByDescending(a => a.Total).ThenBy(a => a.Name)
                .Select(a => new ReportLineDto { AccountId = a.AccountId, AccountName = a.Name, Amount = a.Total })
                .ToList();
            var actual = accounts.Sum(a => a.Amount);
            // A zero budget with any spending counts as fully exceeded
            var percentage = b.Amount > 0 ? Math.Round(actual / b.Amount * 100, 2) : (actual > 0 ? 100m : 0m);
            return new BudgetSummaryItemDto
            {
                GroupId = b.GroupId,
                GroupName = b.GroupName,
                BudgetedAmount = b.Amount,
                ActualAmount = actual,
                Percentage = percentage,
                Accounts = accounts
            };
        }).ToList();
    }

    public async Task<BudgetOverviewDto> GetPeriodOverviewAsync(Guid userId, int year, int month)
    {
        Period.Validate(year, month);
        var periodStart = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc);
        var periodEnd = periodStart.AddMonths(1);

        var totalBudgeted = await db.Budgets
            .Where(b => b.UserId == userId && b.Year == year && b.Month == month)
            .SumAsync(b => b.Amount);

        // Net figures, like the income statement: expenses are debits minus credits (refunds),
        // income is credits minus debits.
        var totalActual = await db.EntryLines
            .Where(el =>
                el.Entry.UserId == userId &&
                !el.Entry.IsClosing &&
                el.Account.Nature == NatureType.Expense &&
                el.Entry.Date >= periodStart &&
                el.Entry.Date < periodEnd)
            .SumAsync(el => el.Type == EntryLineType.Debit ? el.Amount : -el.Amount);

        var totalIncome = await db.EntryLines
            .Where(el =>
                el.Entry.UserId == userId &&
                !el.Entry.IsClosing &&
                el.Account.Nature == NatureType.Income &&
                el.Entry.Date >= periodStart &&
                el.Entry.Date < periodEnd)
            .SumAsync(el => el.Type == EntryLineType.Credit ? el.Amount : -el.Amount);

        return new BudgetOverviewDto
        {
            TotalBudgeted = totalBudgeted,
            TotalActual = totalActual,
            TotalIncome = totalIncome
        };
    }

    public async Task<List<BudgetResponseDto>> ReplicatePreviousMonthAsync(Guid userId, int year, int month)
    {
        Period.Validate(year, month);
        var previous = new DateTime(year, month, 1).AddMonths(-1);

        // Checked under the budget lock: two replications at once can't both find the month empty.
        await using var tx = await db.Database.BeginTransactionAsync();
        await LockBudgetsAsync(userId);

        // Archived rubros are skipped: they keep their budget in the previous month only.
        var previousBudgets = await db.Budgets
            .Where(b => b.UserId == userId && b.Year == previous.Year && b.Month == previous.Month && !b.Group.Archived)
            .ToListAsync();

        if (previousBudgets.Count == 0)
            throw new ValidationException("No hay presupuesto en el mes anterior para replicar (los rubros archivados no se replican).");

        var currentHasBudgets = await db.Budgets
            .AnyAsync(b => b.UserId == userId && b.Year == year && b.Month == month);

        if (currentHasBudgets)
            throw new ValidationException("Ya existe un presupuesto cargado para este período.");

        var items = previousBudgets
            .Select(b => new UpsertBudgetRequestDto { GroupId = b.GroupId, Year = year, Month = month, Amount = b.Amount })
            .ToList();

        ValidateItems(items);
        var results = await SaveItemsAsync(userId, items);
        await tx.CommitAsync();
        return results;
    }
}
