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
            .OrderBy(b => b.Account.Group.Name).ThenBy(b => b.Account.Name)
            .Select(b => new BudgetResponseDto
            {
                Id = b.Id,
                AccountId = b.AccountId,
                AccountName = b.Account.Name,
                GroupId = b.Account.GroupId,
                GroupName = b.Account.Group.Name,
                Year = b.Year,
                Month = b.Month,
                Amount = b.Amount
            })
            .ToListAsync();
    }

    // One row per expense account and month; more than this in one request isn't a real budget.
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
        if (items.GroupBy(i => (i.AccountId, i.Year, i.Month)).Any(g => g.Count() > 1))
            throw new ValidationException("Each account can appear only once per period.");
    }

    private Task LockBudgetsAsync(Guid userId) => BudgetLock.AcquireAsync(db, userId);

    // Inserts or updates every item with one SaveChanges, so a request is saved whole or not at
    // all. Runs inside the caller's transaction and budget lock.
    private async Task<List<BudgetResponseDto>> SaveItemsAsync(Guid userId, List<UpsertBudgetRequestDto> items)
    {
        var accountIds = items.Select(i => i.AccountId).Distinct().ToList();

        // Another user's account counts as invalid, like an unknown one.
        var accounts = await db.Accounts
            .Where(a => a.UserId == userId && accountIds.Contains(a.Id) && a.Nature == NatureType.Expense)
            .Select(a => new { a.Id, a.Name, a.Archived, a.GroupId, GroupName = a.Group.Name, GroupArchived = a.Group.Archived })
            .ToListAsync();

        if (accounts.Count != accountIds.Count)
            throw new ValidationException("One or more accounts are invalid or not of Expense type.");
        // Its past months stay as they are; it takes no new or changed budgets until unarchived.
        if (accounts.FirstOrDefault(a => a.Archived || a.GroupArchived) is { } archived)
            throw new ValidationException($"The account \"{archived.Name}\" is archived. Unarchive it to budget it.");
        var byId = accounts.ToDictionary(a => a.Id);

        var periods = items.Select(i => i.Year * 100 + i.Month).Distinct().ToList();
        var existing = await db.Budgets
            .Where(b => b.UserId == userId && accountIds.Contains(b.AccountId) && periods.Contains(b.Year * 100 + b.Month))
            .ToDictionaryAsync(b => (b.AccountId, b.Year, b.Month));

        var saved = new List<Budget>(items.Count);
        foreach (var item in items)
        {
            if (existing.TryGetValue((item.AccountId, item.Year, item.Month), out var budget))
            {
                budget.Amount = item.Amount;
            }
            else
            {
                budget = new Budget
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    AccountId = item.AccountId,
                    Year = item.Year,
                    Month = item.Month,
                    Amount = item.Amount
                };
                db.Budgets.Add(budget);
            }
            saved.Add(budget);
        }
        await db.SaveChangesAsync();

        return saved.Select(b =>
        {
            var account = byId[b.AccountId];
            return new BudgetResponseDto
            {
                Id = b.Id,
                AccountId = b.AccountId,
                AccountName = account.Name,
                GroupId = account.GroupId,
                GroupName = account.GroupName,
                Year = b.Year,
                Month = b.Month,
                Amount = b.Amount
            };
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

        // Each budget counts for its account's current rubro, like the account's spending does.
        var budgets = await db.Budgets
            .Where(b => b.UserId == userId && b.Year == year && b.Month == month)
            .Select(b => new { b.AccountId, b.Account.GroupId, GroupName = b.Account.Group.Name, b.Amount })
            .ToListAsync();

        var groupIds = budgets.Select(b => b.GroupId).Distinct().ToList();

        // Net spending per account of the budgeted rubros: debits minus credits (refunds), the
        // same figure the income statement shows.
        var actuals = await db.EntryLines
            .Where(el =>
                groupIds.Contains(el.Account.GroupId) &&
                el.Entry.UserId == userId &&
                !el.Entry.IsClosing &&
                el.Entry.Date >= periodStart &&
                el.Entry.Date < periodEnd)
            .GroupBy(el => el.AccountId)
            .Select(g => new { AccountId = g.Key, Total = g.Sum(el => el.Type == EntryLineType.Debit ? el.Amount : -el.Amount) })
            .ToDictionaryAsync(a => a.AccountId, a => a.Total);

        // Budgeted accounts, and unbudgeted ones that spent: their spending counts for the rubro too.
        var accountIds = budgets.Select(b => b.AccountId).Union(actuals.Keys).ToList();
        var accounts = await db.Accounts
            .Where(a => a.UserId == userId && accountIds.Contains(a.Id))
            .Select(a => new { a.Id, a.Name, a.GroupId })
            .ToListAsync();
        var budgetByAccount = budgets.ToDictionary(b => b.AccountId, b => b.Amount);

        return budgets
            .GroupBy(b => new { b.GroupId, b.GroupName })
            .OrderBy(g => g.Key.GroupName)
            .Select(g =>
            {
                var lines = accounts
                    .Where(a => a.GroupId == g.Key.GroupId)
                    .Select(a =>
                    {
                        var budgeted = budgetByAccount.TryGetValue(a.Id, out var amount) ? amount : (decimal?)null;
                        var actual = actuals.GetValueOrDefault(a.Id);
                        return new BudgetAccountLineDto
                        {
                            AccountId = a.Id,
                            AccountName = a.Name,
                            BudgetedAmount = budgeted,
                            ActualAmount = actual,
                            Percentage = budgeted is { } b ? Percentage(actual, b) : null
                        };
                    })
                    .OrderByDescending(l => l.ActualAmount).ThenBy(l => l.AccountName)
                    .ToList();
                var budgetedTotal = g.Sum(b => b.Amount);
                var actualTotal = lines.Sum(l => l.ActualAmount);
                return new BudgetSummaryItemDto
                {
                    GroupId = g.Key.GroupId,
                    GroupName = g.Key.GroupName,
                    BudgetedAmount = budgetedTotal,
                    ActualAmount = actualTotal,
                    Percentage = Percentage(actualTotal, budgetedTotal),
                    Accounts = lines
                };
            })
            .ToList();
    }

    // A zero budget with any spending counts as fully exceeded
    private static decimal Percentage(decimal actual, decimal budgeted) =>
        budgeted > 0 ? Math.Round(actual / budgeted * 100, 2) : (actual > 0 ? 100m : 0m);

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

        // Archived accounts are skipped: they keep their budget in the previous month only.
        var previousBudgets = await db.Budgets
            .Where(b => b.UserId == userId && b.Year == previous.Year && b.Month == previous.Month &&
                        !b.Account.Archived && !b.Account.Group.Archived)
            .ToListAsync();

        if (previousBudgets.Count == 0)
            throw new ValidationException("No hay presupuesto en el mes anterior para replicar (las cuentas archivadas no se replican).");

        var currentHasBudgets = await db.Budgets
            .AnyAsync(b => b.UserId == userId && b.Year == year && b.Month == month);

        if (currentHasBudgets)
            throw new ValidationException("Ya existe un presupuesto cargado para este período.");

        var items = previousBudgets
            .Select(b => new UpsertBudgetRequestDto { AccountId = b.AccountId, Year = year, Month = month, Amount = b.Amount })
            .ToList();

        ValidateItems(items);
        var results = await SaveItemsAsync(userId, items);
        await tx.CommitAsync();
        return results;
    }
}
