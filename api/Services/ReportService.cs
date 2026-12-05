using api.Exceptions;
using api.Data;
using api.DTOs;
using api.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace api.Services;

public class ReportService(AppDbContext db) : IReportService
{
    private static readonly HashSet<NatureType> DebitNormalNatures = [NatureType.Asset, NatureType.Expense];
    private const string UnclosedResultLineName = "Resultado del ejercicio (no cerrado)";

    private static decimal NetAmount(NatureType nature, IEnumerable<(EntryLineType Type, decimal Amount)> lines)
    {
        bool isDebitNormal = DebitNormalNatures.Contains(nature);
        return lines.Sum(l => (isDebitNormal == (l.Type == EntryLineType.Debit)) ? l.Amount : -l.Amount);
    }

    private sealed record Line(Guid AccountId, string Name, NatureType Nature, Guid GroupId, string GroupName, EntryLineType Type, decimal Amount);

    // One line per rubro of the given nature, with the net amount of each of its accounts.
    // Rubros and accounts are listed from the largest amount down.
    private static List<ReportGroupLineDto> GroupLines(IEnumerable<Line> lines, NatureType nature) => lines
        .Where(l => l.Nature == nature)
        .GroupBy(l => new { l.GroupId, l.GroupName })
        .Select(g =>
        {
            var accounts = g
                .GroupBy(l => new { l.AccountId, l.Name })
                .Select(a => new ReportLineDto
                {
                    AccountId = a.Key.AccountId,
                    AccountName = a.Key.Name,
                    Amount = NetAmount(nature, a.Select(l => (l.Type, l.Amount)))
                })
                .OrderByDescending(a => a.Amount).ThenBy(a => a.AccountName)
                .ToList();
            return new ReportGroupLineDto
            {
                GroupId = g.Key.GroupId,
                GroupName = g.Key.GroupName,
                Amount = accounts.Sum(a => a.Amount),
                Accounts = accounts
            };
        })
        .OrderByDescending(g => g.Amount).ThenBy(g => g.GroupName)
        .ToList();

    public async Task<IncomeStatementDto> GetIncomeStatementAsync(Guid userId, int year, int month)
    {
        Period.Validate(year, month);
        var periodStart = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc);
        var periodEnd = periodStart.AddMonths(1);

        var lines = await db.EntryLines
            .Where(el =>
                el.Entry.UserId == userId &&
                !el.Entry.IsClosing &&
                (el.Account.Nature == NatureType.Income || el.Account.Nature == NatureType.Expense) &&
                el.Entry.Date >= periodStart &&
                el.Entry.Date < periodEnd)
            .Select(el => new Line(el.AccountId, el.Account.Name, el.Account.Nature, el.Account.GroupId, el.Account.Group.Name, el.Type, el.Amount))
            .ToListAsync();

        var income = GroupLines(lines, NatureType.Income);
        var expenses = GroupLines(lines, NatureType.Expense);

        var totalIncome = income.Sum(l => l.Amount);
        var totalExpenses = expenses.Sum(l => l.Amount);

        return new IncomeStatementDto
        {
            Year = year,
            Month = month,
            Income = income,
            Expenses = expenses,
            TotalIncome = totalIncome,
            TotalExpenses = totalExpenses,
            NetResult = totalIncome - totalExpenses
        };
    }

    public async Task<BalanceSheetDto> GetBalanceSheetAsync(Guid userId, int year)
    {
        Period.ValidateYear(year);
        var cutoff = new DateTime(year + 1, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        var lines = await db.EntryLines
            .Where(el => el.Entry.UserId == userId && el.Entry.Date < cutoff)
            .Select(el => new Line(el.AccountId, el.Account.Name, el.Account.Nature, el.Account.GroupId, el.Account.Group.Name, el.Type, el.Amount))
            .ToListAsync();

        List<ReportGroupLineDto> LinesForNature(NatureType nature) => GroupLines(lines, nature);

        var assets = LinesForNature(NatureType.Asset);
        var liabilities = LinesForNature(NatureType.Liability);
        var equity = LinesForNature(NatureType.Equity);

        var netResult = LinesForNature(NatureType.Income).Sum(l => l.Amount)
            - LinesForNature(NatureType.Expense).Sum(l => l.Amount);

        if (netResult != 0)
        {
            equity.Add(new ReportGroupLineDto { GroupId = Guid.Empty, GroupName = UnclosedResultLineName, Amount = netResult, Accounts = [] });
        }

        return new BalanceSheetDto
        {
            Year = year,
            Assets = assets,
            Liabilities = liabilities,
            Equity = equity,
            TotalAssets = assets.Sum(l => l.Amount),
            TotalLiabilities = liabilities.Sum(l => l.Amount),
            TotalEquity = equity.Sum(l => l.Amount)
        };
    }

    // Net expenses (debits minus credits, excluding closings) for the `months` months ending at
    // year/month, of every expense account, one account, or the accounts of one rubro.
    public async Task<List<MonthlyAmountDto>> GetExpenseTrendAsync(Guid userId, int year, int month, int months, Guid? accountId, Guid? groupId = null)
    {
        if (accountId != null && groupId != null)
            throw new ValidationException("Filter by an account or by a rubro, not both.");
        Period.Validate(year, month);
        if (months is < 1 or > 36)
            throw new ValidationException("Months must be between 1 and 36.");
        var periodEnd = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1);
        var periodStart = periodEnd.AddMonths(-months);

        var totals = await db.EntryLines
            .Where(el =>
                el.Entry.UserId == userId &&
                !el.Entry.IsClosing &&
                el.Account.Nature == NatureType.Expense &&
                (accountId == null || el.AccountId == accountId) &&
                (groupId == null || el.Account.GroupId == groupId) &&
                el.Entry.Date >= periodStart &&
                el.Entry.Date < periodEnd)
            .GroupBy(el => new { el.Entry.Date.Year, el.Entry.Date.Month, el.Type })
            .Select(g => new { g.Key.Year, g.Key.Month, g.Key.Type, Total = g.Sum(el => el.Amount) })
            .ToListAsync();

        return Enumerable.Range(0, months)
            .Select(i => periodStart.AddMonths(i))
            .Select(d => new MonthlyAmountDto
            {
                Year = d.Year,
                Month = d.Month,
                Amount = NetAmount(NatureType.Expense, totals
                    .Where(t => t.Year == d.Year && t.Month == d.Month)
                    .Select(t => (t.Type, t.Total)))
            })
            .ToList();
    }

    // Movements of one account, or of every account of one rubro, in a month.
    public async Task<List<AccountMovementDto>> GetAccountMovementsAsync(Guid userId, Guid? accountId, Guid? groupId, int year, int month)
    {
        Period.Validate(year, month);
        if ((accountId == null) == (groupId == null))
            throw new ValidationException("Give either an account or a rubro.");
        // Another user's account or rubro is reported as missing, so ids can't be probed.
        if (accountId != null && !await db.Accounts.AnyAsync(a => a.Id == accountId && a.UserId == userId))
            throw new NotFoundException("Account not found.");
        if (groupId != null && !await db.AccountGroups.AnyAsync(g => g.Id == groupId && g.UserId == userId))
            throw new NotFoundException("Rubro not found.");
        var periodStart = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc);
        var periodEnd = periodStart.AddMonths(1);

        return await db.EntryLines
            .Where(el =>
                el.Entry.UserId == userId &&
                !el.Entry.IsClosing &&
                (accountId == null || el.AccountId == accountId) &&
                (groupId == null || el.Account.GroupId == groupId) &&
                el.Entry.Date >= periodStart &&
                el.Entry.Date < periodEnd)
            .OrderByDescending(el => el.Entry.Date)
            .ThenBy(el => el.Entry.Title)
            .Select(el => new AccountMovementDto
            {
                EntryId = el.EntryId,
                EntryTitle = el.Entry.Title,
                Date = el.Entry.Date,
                AccountId = el.AccountId,
                AccountName = el.Account.Name,
                Type = el.Type,
                Amount = el.Amount
            })
            .ToListAsync();
    }
}
