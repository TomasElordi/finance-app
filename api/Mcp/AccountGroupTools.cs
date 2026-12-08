using api.Infrastructure;
using System.ComponentModel;
using api.DTOs;
using api.Models.Enums;
using api.Services;
using ModelContextProtocol.Server;

namespace api.Mcp;

// Rubros: groups of accounts of one nature (e.g. Alimentos holds Carnicería and Verdulería).
// They take no journal entries; every account belongs to exactly one.
[McpServerToolType]
public class AccountGroupTools(IAccountService accountService, IHttpContextAccessor httpContextAccessor)
{
    private Guid CurrentUserId =>
        httpContextAccessor.HttpContext?.User.GetUserId() ?? throw new UnauthorizedAccessException();

    [McpServerTool(Name = "list_account_groups")]
    [Description("Lists the user's rubros (account groups): id, name, nature, how many accounts they hold (archived ones included), the sum of those accounts' balances and whether it's archived. Archived rubros are no longer in use: they take no accounts. Budgets are per account; a rubro's budget is the sum of its accounts'. Every account belongs to exactly one rubro of its own nature; see each account's rubro in list_accounts.")]
    public Task<List<AccountGroupResponseDto>> ListAccountGroups()
        => accountService.GetGroupsAsync(CurrentUserId);

    [McpServerTool(Name = "create_account_group")]
    [Description("Creates an empty rubro (account group), e.g. \"Alimentos\". Then create accounts in it with create_account, or move existing ones with update_account. Check list_account_groups first to avoid duplicates.")]
    public Task<object> CreateAccountGroup(
        [Description("Rubro name, e.g. \"Alimentos\"")] string name,
        [Description("'Asset', 'Liability', 'Equity', 'Income' or 'Expense'; its accounts must have the same nature")] NatureType nature)
        => McpErrors.Run(async () =>
            await accountService.CreateGroupAsync(CurrentUserId, new PostAccountGroupRequestDto { Name = name ?? "", Nature = nature }));

    [McpServerTool(Name = "update_account_group", Idempotent = true)]
    [Description("Renames a rubro (account group). Its accounts don't change.")]
    public Task<object> UpdateAccountGroup(
        [Description("Rubro id from list_account_groups")] Guid groupId,
        [Description("New name")] string name)
        => McpErrors.Run(async () =>
            await accountService.RenameGroupAsync(CurrentUserId, groupId, new PutAccountGroupRequestDto { Name = name ?? "" }));

    [McpServerTool(Name = "merge_account_groups", Destructive = true)]
    [Description("Merges one rubro into another of the same nature: moves all the accounts of the source rubro into the target, with their budgets, and deletes the source. Journal entries and balances don't change. Confirm with the user before running it.")]
    public Task<object> MergeAccountGroups(
        [Description("Id of the rubro that is merged and deleted")] Guid sourceGroupId,
        [Description("Id of the rubro that receives its accounts")] Guid targetGroupId)
        => McpErrors.Run(async () =>
            await accountService.MergeGroupAsync(CurrentUserId, sourceGroupId, targetGroupId));

    [McpServerTool(Name = "archive_account_group", Idempotent = true)]
    [Description("Archives a rubro (account group) the user no longer uses, or unarchives it. Only a rubro whose accounts are all archived (or that has none) can be archived: archive its accounts with archive_account, move them with update_account or use merge_account_groups first. Its accounts keep the budgets of past months, which still show in get_budget, but it takes no new accounts, account moves or merges into it, its accounts take no budgets, and replicate_previous_budget skips them, until it's unarchived.")]
    public Task<object> ArchiveAccountGroup(
        [Description("Rubro id from list_account_groups")] Guid groupId,
        [Description("True to archive, false to unarchive")] bool archived = true)
        => McpErrors.Run(async () =>
            await accountService.SetGroupArchivedAsync(CurrentUserId, groupId, archived));

    [McpServerTool(Name = "delete_account_group", Destructive = true)]
    [Description("Deletes an empty rubro (account group). A rubro that still has accounts can't be deleted: move them with update_account or use merge_account_groups.")]
    public async Task<string> DeleteAccountGroup([Description("Rubro id from list_account_groups")] Guid groupId)
    {
        var result = await McpErrors.Run(async () => await accountService.DeleteGroupAsync(CurrentUserId, groupId)
            ? (object)"Rubro deleted."
            : "Not found: rubro not found.");
        return result.ToString()!;
    }
}
