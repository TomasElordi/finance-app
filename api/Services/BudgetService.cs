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

        var accountIds = items.Select(i => i.AccountId).Distinct().ToList();

        var validAccounts = await db.Accounts
            .Where(a => a.UserId == userId && accountIds.Contains(a.Id) && a.Nature == NatureType.Expense)
            .Select(a => a.Id)
            .ToListAsync();

        if (validAccounts.Count != accountIds.Count)
            throw new ValidationException("One or more accounts are invalid or not of Expense type.");

        var results = new List<BudgetResponseDto>();

        foreach (var item in items)
        {
            var existing = await db.Budgets
                .FirstOrDefaultAsync(b => b.UserId == userId && b.AccountId == item.AccountId && b.Year == item.Year && b.Month == item.Month);

            if (existing != null)
            {
                existing.Amount = item.Amount;
            }
            else
            {
                existing = new Budget
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    AccountId = item.AccountId,
                    Year = item.Year,
                    Month = item.Month,
                    Amount = item.Amount
                };
                db.Budgets.Add(existing);
            }

            await db.SaveChangesAsync();

            var accountName = await db.Accounts
                .Where(a => a.Id == item.AccountId)
                .Select(a => a.Name)
                .FirstAsync();

            results.Add(new BudgetResponseDto
            {
                Id = existing.Id,
                AccountId = existing.AccountId,
                AccountName = accountName,
                Year = existing.Year,
                Month = existing.Month,
                Amount = existing.Amount
            });
        }

        return results;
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

        return await UpsertBudgetsAsync(userId, items);
    }
}
