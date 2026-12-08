using api.Infrastructure;
using System.ComponentModel;
using api.DTOs;
using api.Exceptions;
using api.Models.Enums;
using api.Services;
using ModelContextProtocol.Server;

namespace api.Mcp;

[McpServerToolType]
public class EntryTools(IEntryService entryService, IAccountService accountService, IHttpContextAccessor httpContextAccessor)
{
    private Guid CurrentUserId =>
        httpContextAccessor.HttpContext?.User.GetUserId() ?? throw new UnauthorizedAccessException();

    [McpServerTool(Name = "list_accounts")]
    [Description("Lists the chart of accounts for the current user: id, name, nature (Asset/Liability/Equity/Income/Expense), current balance, the rubro (groupId, groupName) each account belongs to and whether it's archived. Use this to resolve an account name to the AccountId that create_entry needs. Entries always go to accounts, never to rubros. Archived accounts are no longer in use: don't propose entries or card purchases on them.")]
    public Task<List<AccountResponseDto>> ListAccounts()
        => accountService.GetAccountsAsync(CurrentUserId);

    [McpServerTool(Name = "create_account")]
    [Description("Adds an account to the user's chart of accounts, inside a rubro (account group) of the same nature. Check list_accounts first to avoid duplicates, and list_account_groups for the rubro; create the rubro with create_account_group if it doesn't exist. Nature: Asset (cash, bank, receivables), Liability (debts, credit card), Equity, Income or Expense (spending categories).")]
    public Task<object> CreateAccount(
        [Description("Account name, e.g. \"Carnicería\" or \"Banco Galicia\"")] string name,
        [Description("'Asset', 'Liability', 'Equity', 'Income' or 'Expense'")] NatureType nature,
        [Description("Id of the rubro (from list_account_groups) the account goes in; it must have the same nature")] Guid groupId)
        => McpErrors.Run(async () =>
            await accountService.CreateAccountAsync(CurrentUserId, new PostAccountRequestDto { Name = name ?? "", Nature = nature, GroupId = groupId }));

    [McpServerTool(Name = "update_account", Idempotent = true)]
    [Description("Renames an account and/or moves it to another rubro of the same nature. Send the current name to only move it, and the current groupId to only rename it (both from list_accounts). Its journal entries and balance don't change.")]
    public Task<object> UpdateAccount(
        [Description("Account id from list_accounts")] Guid accountId,
        [Description("The account's name, new or current")] string name,
        [Description("The rubro id, new or current (from list_account_groups)")] Guid groupId)
        => McpErrors.Run(async () =>
            await accountService.UpdateAccountAsync(CurrentUserId, accountId, new PutAccountRequestDto { Name = name ?? "", GroupId = groupId }));

    [McpServerTool(Name = "archive_account", Idempotent = true)]
    [Description("Archives an account the user no longer uses, or unarchives it. An account can be archived only if its balance is exactly 0 (for Income and Expense accounts, usually after close_month) and no running card purchase uses it (installments still to pay, or a recurring charge that hasn't ended); change those purchases' account first. An archived account keeps its entries and still shows in movements and past reports, but takes no new entries, card purchases or budgets (past budgets stay), and entries that already use it can't be edited or deleted, until it's unarchived. An account inside an archived rubro can't be unarchived: unarchive the rubro or move the account first.")]
    public Task<object> ArchiveAccount(
        [Description("Account id from list_accounts")] Guid accountId,
        [Description("True to archive, false to unarchive")] bool archived = true)
        => McpErrors.Run(async () =>
            await accountService.SetAccountArchivedAsync(CurrentUserId, accountId, archived));

    [McpServerTool(Name = "close_month")]
    [Description("Closes the PREVIOUS calendar month (not the current one): creates the closing entry that moves the balances of every Income and Expense account, as of that month's last day, to the \"Resultados Anteriores\" equity account. Fails if that month is already closed. Confirm with the user before running it.")]
    public async Task<string> CloseMonth()
    {
        var result = await McpErrors.Run(async () =>
        {
            var entry = await entryService.CreateClosingEntryAsync(CurrentUserId);
            return (object)$"Created closing entry {entry.Id}: \"{entry.Title}\" on {entry.Date:yyyy-MM-dd} with {entry.EntryLines.Count} line(s).";
        });
        return result.ToString()!;
    }

    [McpServerTool(Name = "list_entries")]
    [Description("Lists journal entries (asientos) for the current user, most recent first, with their lines. Results are paginated; use totalPages to know if there are more.")]
    public Task<GetEntriesResponseDto> ListEntries(
        [Description("Page number, starting at 1")] int page = 1,
        [Description("Entries per page (1-100)")] int pageSize = 20)
        => entryService.GetEntriesAsync(CurrentUserId, Math.Max(page, 1), Math.Clamp(pageSize, 1, 100));

    [McpServerTool(Name = "create_entry")]
    [Description("Creates a new journal entry (asiento contable). The entry lines must balance: the sum of Debit amounts must equal the sum of Credit amounts. Lines go to accounts (from list_accounts), never to rubros (account groups), and never to archived accounts.")]
    public async Task<string> CreateEntry(
        [Description("Short title for the entry")] string title,
        [Description("Date of the entry, e.g. 2026-09-07")] DateTimeOffset date,
        [Description("Entry lines. Each needs accountId (from list_accounts), type ('Debit' or 'Credit'), and a positive amount.")] List<EntryLineInput> lines,
        [Description("Optional free-text description")] string? description = null)
    {
        var dto = new PostEntryRequestDto
        {
            Title = title,
            Description = description,
            Date = date,
            EntryLines = lines.Select(l => new EntryLineRequestDto
            {
                AccountId = l.AccountId,
                Amount = l.Amount,
                Type = l.Type
            }).ToList()
        };

        try
        {
            ValidateTitle(title, description);
            var entry = await entryService.CreateEntryAsync(CurrentUserId, dto);
            return $"Created entry {entry.Id}: \"{entry.Title}\" on {entry.Date:yyyy-MM-dd} with {entry.EntryLines.Count} line(s).";
        }
        catch (ValidationException ex)
        {
            return $"Validation error: {ex.Message}";
        }
        catch (ConflictException ex)
        {
            return $"Conflict: {ex.Message}";
        }
    }

    [McpServerTool(Name = "update_entry", Idempotent = true)]
    [Description("Replaces a journal entry: title, description, date and all its lines (the old lines are discarded, so send every line, not only the changed ones). The lines must balance like in create_entry. Get the entry and its current lines from list_entries. An entry with a line on an archived account can't be edited, and no line can go to one: unarchive the account first.")]
    public async Task<string> UpdateEntry(
        [Description("Entry id from list_entries")] Guid entryId,
        [Description("Short title for the entry")] string title,
        [Description("Date of the entry, e.g. 2026-09-07")] DateTimeOffset date,
        [Description("All the entry lines. Each needs accountId (from list_accounts), type ('Debit' or 'Credit'), and a positive amount.")] List<EntryLineInput> lines,
        [Description("Optional free-text description")] string? description = null)
    {
        var dto = new PutEntryRequestDto
        {
            Title = title,
            Description = description,
            Date = date,
            EntryLines = lines.Select(l => new EntryLineRequestDto
            {
                AccountId = l.AccountId,
                Amount = l.Amount,
                Type = l.Type
            }).ToList()
        };

        var result = await McpErrors.Run(async () =>
        {
            ValidateTitle(title, description);
            var entry = await entryService.UpdateEntryAsync(CurrentUserId, entryId, dto)
                ?? throw new NotFoundException("Entry not found.");
            return (object)$"Updated entry {entry.Id}: \"{entry.Title}\" on {entry.Date:yyyy-MM-dd} with {entry.EntryLines.Count} line(s).";
        });
        return result.ToString()!;
    }

    [McpServerTool(Name = "delete_entry", Destructive = true)]
    [Description("Deletes a journal entry and reverts its effect on the account balances. Get the id from list_entries. An entry with a line on an archived account can't be deleted: unarchive the account first. Confirm with the user before deleting.")]
    public async Task<string> DeleteEntry([Description("Entry id from list_entries")] Guid entryId)
    {
        var result = await McpErrors.Run(async () => await entryService.DeleteEntryAsync(CurrentUserId, entryId)
            ? (object)"Entry deleted."
            : "Not found: entry not found.");
        return result.ToString()!;
    }

    // The REST API enforces these with data annotations, which MCP calls don't go through.
    private static void ValidateTitle(string title, string? description)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Length > 200)
            throw new ValidationException("Title is required and can't exceed 200 characters.");
        if (description?.Length > 1000)
            throw new ValidationException("Description can't exceed 1000 characters.");
    }
}

public class EntryLineInput
{
    public required Guid AccountId { get; set; }
    public required EntryLineType Type { get; set; }
    public required decimal Amount { get; set; }
}
