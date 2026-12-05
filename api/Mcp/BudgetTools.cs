using api.Infrastructure;
using System.ComponentModel;
using api.DTOs;
using api.Exceptions;
using api.Services;
using ModelContextProtocol.Server;
using static api.Mcp.McpErrors;

namespace api.Mcp;

// Monthly budget (presupuesto) per expense rubro (account group).
[McpServerToolType]
public class BudgetTools(IBudgetService service, IHttpContextAccessor httpContextAccessor, TimeProvider clock)
{
    private Guid CurrentUserId =>
        httpContextAccessor.HttpContext?.User.GetUserId() ?? throw new UnauthorizedAccessException();

    [McpServerTool(Name = "get_budget", ReadOnly = true)]
    [Description("""
        Budget status for one month: for each budgeted expense rubro (account group), the budgeted amount, the actual amount spent by its accounts, the percentage used and the spending of each account; plus the month totals (total budgeted, total actual spending and total income).
        Use it to answer how the user is doing against their budget.
        """)]
    public Task<object> GetBudget(
        [Description("Year, e.g. 2026. Defaults to the current year.")] int? year = null,
        [Description("Month 1-12. Defaults to the current month.")] int? month = null)
    {
        var (y, m) = Period(year, month);
        return Run(async () =>
        {
            ValidatePeriod(y, m);
            var userId = CurrentUserId;
            return (object)new
            {
                Year = y,
                Month = m,
                Overview = await service.GetPeriodOverviewAsync(userId, y, m),
                Rubros = await service.GetPeriodSummaryAsync(userId, y, m)
            };
        });
    }

    [McpServerTool(Name = "list_budgets", ReadOnly = true)]
    [Description("Lists the budget rows of a month (budget id, rubro id and name, amount). Use it to get the budgetId delete_budget needs.")]
    public Task<object> ListBudgets(
        [Description("Year, e.g. 2026. Defaults to the current year.")] int? year = null,
        [Description("Month 1-12. Defaults to the current month.")] int? month = null)
    {
        var (y, m) = Period(year, month);
        return Run(async () =>
        {
            ValidatePeriod(y, m);
            return (object)await service.GetBudgetsAsync(CurrentUserId, y, m);
        });
    }

    [McpServerTool(Name = "set_budgets", Idempotent = true)]
    [Description("Sets the budgeted amount of one or more expense rubros (account groups) for a month. Budgets are per rubro, never per account: a rubro's budget covers the spending of all its accounts. Existing amounts for those rubros are replaced; other rubros are left as they are. Rubros must be Expense rubros from list_account_groups that aren't archived.")]
    public Task<object> SetBudgets(
        [Description("Year, e.g. 2026")] int year,
        [Description("Month 1-12")] int month,
        [Description("Rubros and their budgeted amount")] List<BudgetInput> items)
        => Run(async () =>
        {
            ValidatePeriod(year, month);
            if (items.Count == 0)
                throw new ValidationException("At least one item is required.");
            if (items.Any(i => i.Amount < 0m))
                throw new ValidationException("Amounts can't be negative.");
            if (items.Select(i => i.GroupId).Distinct().Count() != items.Count)
                throw new ValidationException("Each rubro can appear only once.");

            return (object)await service.UpsertBudgetsAsync(CurrentUserId, items
                .Select(i => new UpsertBudgetRequestDto { GroupId = i.GroupId, Year = year, Month = month, Amount = i.Amount })
                .ToList());
        });

    [McpServerTool(Name = "replicate_previous_budget")]
    [Description("Copies the previous month's budget into year/month, skipping archived rubros. Fails if that month already has a budget or the previous month has none (archived rubros not counted).")]
    public Task<object> ReplicatePreviousBudget(
        [Description("Target year, e.g. 2026")] int year,
        [Description("Target month 1-12")] int month)
        => Run(async () =>
        {
            ValidatePeriod(year, month);
            return (object)await service.ReplicatePreviousMonthAsync(CurrentUserId, year, month);
        });

    [McpServerTool(Name = "delete_budget", Destructive = true)]
    [Description("Deletes one budget row (one rubro in one month). Get the id from list_budgets. Confirm with the user before deleting.")]
    public Task<object> DeleteBudget([Description("Budget id from list_budgets")] Guid budgetId)
        => Run(async () => await service.DeleteBudgetAsync(CurrentUserId, budgetId)
            ? (object)"Budget deleted."
            : "Not found: budget not found.");

    private (int, int) Period(int? year, int? month)
    {
        var (currentYear, currentMonth) = ArgentinaTime.CurrentPeriod(clock);
        return (year ?? currentYear, month ?? currentMonth);
    }
}

public class BudgetInput
{
    [Description("Expense rubro id from list_account_groups")]
    public required Guid GroupId { get; set; }
    [Description("Budgeted amount for the month, zero or positive")]
    public required decimal Amount { get; set; }
}
