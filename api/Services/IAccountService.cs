using api.DTOs;

namespace api.Services;

public interface IAccountService
{
    Task<List<AccountResponseDto>> GetAccountsAsync(Guid userId);
    Task<AccountResponseDto> CreateAccountAsync(Guid userId, PostAccountRequestDto dto);
    Task<AccountResponseDto> UpdateAccountAsync(Guid userId, Guid accountId, PutAccountRequestDto dto);
    Task<bool> DeleteAccountAsync(Guid userId, Guid accountId);
    Task<AccountResponseDto> SetAccountArchivedAsync(Guid userId, Guid accountId, bool archived);
    Task<AccountResponseDto> SetExpectedDayAsync(Guid userId, Guid accountId, int? expectedDay);

    Task<List<AccountGroupResponseDto>> GetGroupsAsync(Guid userId);
    Task<AccountGroupResponseDto> CreateGroupAsync(Guid userId, PostAccountGroupRequestDto dto);
    Task<AccountGroupResponseDto> RenameGroupAsync(Guid userId, Guid groupId, PutAccountGroupRequestDto dto);
    Task<bool> DeleteGroupAsync(Guid userId, Guid groupId);
    Task<AccountGroupResponseDto> MergeGroupAsync(Guid userId, Guid sourceGroupId, Guid targetGroupId);
    Task<AccountGroupResponseDto> SetGroupArchivedAsync(Guid userId, Guid groupId, bool archived);
    Task<AccountGroupResponseDto> SetGroupIsCashAsync(Guid userId, Guid groupId, bool isCash);
}
