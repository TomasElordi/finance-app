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
                AccountId = b.AccountId,
                AccountName = b.Account.Name,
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

    // Budget writes of one user run one at a time, until the transaction ends. Without it, two
    // requests inserting the same (account, month) both see no row and the second one hits the
    // unique index. Call it right after beginning the transaction.
    private const string BudgetLockPrefix = "budget:";

    private async Task LockBudgetsAsync(Guid userId) =>
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({BudgetLockPrefix + userId}, 0))");

    // Inserts or updates every item with one SaveChanges, so a request is saved whole or not at
    // all. Runs inside the caller's transaction and budget lock.
    private async Task<List<BudgetResponseDto>> SaveItemsAsync(Guid userId, List<UpsertBudgetRequestDto> items)
    {
        var accountIds = items.Select(i => i.AccountId).Distinct().ToList();

        var accountNames = await db.Accounts
            .Where(a => a.UserId == userId && accountIds.Contains(a.Id) && a.Nature == NatureType.Expense)
            .ToDictionaryAsync(a => a.Id, a => a.Name);

        if (accountNames.Count != accountIds.Count)
            throw new ValidationException("One or more accounts are invalid or not of Expense type.");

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

        return saved.Select(b => new BudgetResponseDto
        {
            Id = b.Id,
            AccountId = b.AccountId,
            AccountName = accountNames[b.AccountId],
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
            .Include(b => b.Account)
            .ToListAsync();

        var budgetAccountIds = budgets.Select(b => b.AccountId).ToList();

        // Net spending per expense account: debits minus credits (refunds), the same figure the
        // income statement shows.
        var actuals = await db.EntryLines
            .Where(el =>
                budgetAccountIds.Contains(el.AccountId) &&
                el.Entry.UserId == userId &&
                !el.Entry.IsClosing &&
                el.Entry.Date >= periodStart &&
                el.Entry.Date < periodEnd)
            .GroupBy(el => el.AccountId)
            .Select(g => new { AccountId = g.Key, Total = g.Sum(el => el.Type == EntryLineType.Debit ? el.Amount : -el.Amount) })
            .ToDictionaryAsync(x => x.AccountId, x => x.Total);

        return budgets.Select(b =>
        {
            var actual = actuals.GetValueOrDefault(b.AccountId, 0m);
            // A zero budget with any spending counts as fully exceeded
            var percentage = b.Amount > 0 ? Math.Round(actual / b.Amount * 100, 2) : (actual > 0 ? 100m : 0m);
            return new BudgetSummaryItemDto
            {
                AccountId = b.AccountId,
                AccountName = b.Account.Name,
                BudgetedAmount = b.Amount,
                ActualAmount = actual,
                Percentage = percentage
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

        var previousBudgets = await db.Budgets
            .Where(b => b.UserId == userId && b.Year == previous.Year && b.Month == previous.Month)
            .ToListAsync();

        if (previousBudgets.Count == 0)
            throw new ValidationException("No hay presupuesto en el mes anterior para replicar.");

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
