using System.Security.Claims;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.JSInterop;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class AdminUsers
{
    private long? _currentMemberId;
    private readonly List<MemberEntity> _members = new();
    private readonly List<MemberLoginAttemptEntity> _loginAttempts = new();
    private MemberEntity? _selectedMember;
    private MemberEntity? _selectedMemberOriginal;
    private string _searchText = string.Empty;

    private string _newUserName = string.Empty;
    private string _newDisplayName = string.Empty;
    private string _newRole = "User";
    private string _newPasswordForCreate = string.Empty;
    private string _newPasswordConfirmForCreate = string.Empty;

    private string _selectedPassword = string.Empty;
    private string _selectedPasswordConfirm = string.Empty;
    private string _memberSortColumn = nameof(MemberEntity.UserName);
    private bool _memberSortAscending = true;

    private string? _message;
    private bool _isError;

    private IEnumerable<MemberEntity> _filteredMembers =>
        string.IsNullOrWhiteSpace(_searchText)
            ? _members
            : _members.Where(member =>
                member.UserName.Contains(_searchText, StringComparison.OrdinalIgnoreCase) ||
                member.DisplayName.Contains(_searchText, StringComparison.OrdinalIgnoreCase) ||
                member.Role.Contains(_searchText, StringComparison.OrdinalIgnoreCase));

    private IEnumerable<MemberEntity> _sortedMembers
    {
        get
        {
            var query = _filteredMembers;
            return _memberSortColumn switch
            {
                nameof(MemberEntity.DisplayName) => _memberSortAscending
                    ? query.OrderBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase)
                    : query.OrderByDescending(x => x.DisplayName, StringComparer.OrdinalIgnoreCase),
                nameof(MemberEntity.Role) => _memberSortAscending
                    ? query.OrderBy(x => x.Role, StringComparer.OrdinalIgnoreCase)
                    : query.OrderByDescending(x => x.Role, StringComparer.OrdinalIgnoreCase),
                nameof(MemberEntity.IsActive) => _memberSortAscending
                    ? query.OrderBy(x => x.IsActive).ThenBy(x => x.UserName, StringComparer.OrdinalIgnoreCase)
                    : query.OrderByDescending(x => x.IsActive).ThenBy(x => x.UserName, StringComparer.OrdinalIgnoreCase),
                _ => _memberSortAscending
                    ? query.OrderBy(x => x.UserName, StringComparer.OrdinalIgnoreCase)
                    : query.OrderByDescending(x => x.UserName, StringComparer.OrdinalIgnoreCase)
            };
        }
    }

    private bool CanCreateMember => !string.IsNullOrWhiteSpace(_newUserName)
        && !string.IsNullOrWhiteSpace(_newDisplayName)
        && !string.IsNullOrWhiteSpace(_newPasswordForCreate)
        && !string.IsNullOrWhiteSpace(_newPasswordConfirmForCreate)
        && string.Equals(_newPasswordForCreate, _newPasswordConfirmForCreate, StringComparison.Ordinal)
        && IsPasswordPolicySatisfied(_newUserName, _newPasswordForCreate);

    private bool CanSaveSelectedMember =>
        _selectedMember is not null &&
        !string.IsNullOrWhiteSpace(_selectedMember.DisplayName);

    private bool CanResetSelectedPassword =>
        _selectedMember is not null &&
        !string.IsNullOrWhiteSpace(_selectedPassword) &&
        !string.IsNullOrWhiteSpace(_selectedPasswordConfirm) &&
        string.Equals(_selectedPassword, _selectedPasswordConfirm, StringComparison.Ordinal) &&
        IsPasswordPolicySatisfied(_selectedMember.UserName, _selectedPassword);

    protected override async Task OnInitializedAsync()
    {
        var authState = await AuthenticationStateProvider.GetAuthenticationStateAsync();
        var memberIdValue = authState.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (long.TryParse(memberIdValue, out var memberId))
        {
            _currentMemberId = memberId;
        }

        await LoadMembersAsync();
    }

    private async Task LoadMembersAsync()
    {
        _members.Clear();
        _members.AddRange(await MemberAdministrationService.GetMembersAsync());

        if (_selectedMember is not null)
        {
            var refreshed = _members.FirstOrDefault(x => x.Id == _selectedMember.Id);
            if (refreshed is null)
            {
                ClearSelection();
            }
            else
            {
                _selectedMember = CloneMember(refreshed);
                _selectedMemberOriginal = CloneMember(refreshed);
                await LoadSelectedMemberSecurityAsync();
            }
        }
    }

    private async Task CreateMemberAsync()
    {
        ClearMessage();

        if (!CanCreateMember)
        {
            SetError(Language.T("사용자 생성에 필요한 항목을 모두 입력하고 비밀번호 정책을 확인하세요.", "Complete all required fields and make sure the password meets the requirements."));
            return;
        }

        try
        {
            await MemberAdministrationService.CreateMemberAsync(_newUserName, _newDisplayName, _newPasswordForCreate, _newRole);
            _newUserName = string.Empty;
            _newDisplayName = string.Empty;
            _newRole = "User";
            _newPasswordForCreate = string.Empty;
            _newPasswordConfirmForCreate = string.Empty;
            SetSuccess(Language.T("사용자를 생성했습니다.", "User created successfully."));
            await LoadMembersAsync();
        }
        catch (Exception ex)
        {
            SetExceptionError(ex, "member creation");
        }
    }

    private async Task SaveSelectedMemberAsync()
    {
        if (_selectedMember is null)
        {
            return;
        }

        ClearMessage();

        try
        {
            var roleChanged = _selectedMemberOriginal is not null &&
                              !string.Equals(_selectedMember.Role, _selectedMemberOriginal.Role, StringComparison.OrdinalIgnoreCase);
            var activeChanged = _selectedMemberOriginal is not null &&
                                _selectedMember.IsActive != _selectedMemberOriginal.IsActive;

            if (!IsCurrentUserSelected() && (roleChanged || activeChanged))
            {
                var confirmText = roleChanged && activeChanged
                    ? Language.T($"{_selectedMember.UserName} 사용자의 역할과 계정 상태를 변경하시겠습니까?", $"Update the role and account status for {_selectedMember.UserName}?")
                    : roleChanged
                        ? Language.T($"{_selectedMember.UserName} 사용자의 역할을 변경하시겠습니까?", $"Update the role for {_selectedMember.UserName}?")
                        : Language.T($"{_selectedMember.UserName} 사용자의 계정 상태를 변경하시겠습니까?", $"Update the account status for {_selectedMember.UserName}?");

                if (!await ConfirmAsync(confirmText))
                {
                    return;
                }
            }

            await MemberAdministrationService.UpdateDisplayNameAsync(_selectedMember.Id, _selectedMember.DisplayName);

            if (!IsCurrentUserSelected())
            {
                await MemberAdministrationService.UpdateRoleAsync(_selectedMember.Id, _selectedMember.Role);
                await MemberAdministrationService.SetMemberActiveAsync(_selectedMember.Id, _selectedMember.IsActive);
            }

            SetSuccess(Language.T("사용자 정보를 수정했습니다.", "User details have been updated."));
            await LoadMembersAsync();
            await LoadSelectedMemberSecurityAsync();
        }
        catch (Exception ex)
        {
            SetExceptionError(ex, "member update");
        }
    }

    private async Task ResetSelectedPasswordAsync()
    {
        if (_selectedMember is null)
        {
            return;
        }

        ClearMessage();

        if (!CanResetSelectedPassword)
        {
            SetError(Language.T("새 비밀번호를 입력하고 확인란과 일치하는지 확인하세요.", "Enter a valid new password and confirm that both password fields match."));
            return;
        }

        if (!await ConfirmAsync(Language.T($"{_selectedMember.UserName} 사용자의 비밀번호를 재설정하시겠습니까?", $"Reset the password for {_selectedMember.UserName}?")))
        {
            return;
        }

        try
        {
            await MemberAdministrationService.ChangePasswordAsync(_selectedMember.Id, _selectedPassword);
            _selectedPassword = string.Empty;
            _selectedPasswordConfirm = string.Empty;
            SetSuccess(Language.T("비밀번호를 재설정했습니다.", "The password has been reset."));
            await LoadMembersAsync();
            await LoadSelectedMemberSecurityAsync();
        }
        catch (Exception ex)
        {
            SetExceptionError(ex, "password reset");
        }
    }

    private async Task SelectMember(long memberId)
    {
        var member = _members.FirstOrDefault(x => x.Id == memberId);
        if (member is null)
        {
            return;
        }

        _selectedMember = CloneMember(member);
        _selectedMemberOriginal = CloneMember(member);
        _selectedPassword = string.Empty;
        _selectedPasswordConfirm = string.Empty;
        ClearMessage();
        await LoadSelectedMemberSecurityAsync();
    }

    private void ClearSelection()
    {
        _selectedMember = null;
        _selectedMemberOriginal = null;
        _selectedPassword = string.Empty;
        _selectedPasswordConfirm = string.Empty;
        _loginAttempts.Clear();
    }

    private bool IsSelected(long memberId) => _selectedMember?.Id == memberId;

    private bool IsCurrentUserSelected() => _currentMemberId.HasValue && _selectedMember?.Id == _currentMemberId.Value;

    private void SetMemberSort(string column)
    {
        if (string.Equals(_memberSortColumn, column, StringComparison.Ordinal))
        {
            _memberSortAscending = !_memberSortAscending;
            return;
        }

        _memberSortColumn = column;
        _memberSortAscending = true;
    }

    private string GetSortGlyph(string column)
    {
        if (!string.Equals(_memberSortColumn, column, StringComparison.Ordinal))
        {
            return string.Empty;
        }

        return _memberSortAscending ? "^" : "v";
    }

    private static bool IsPasswordPolicySatisfied(string userName, string password)
    {
        return global::Monitoring.Blazor.Services.MemberAuthService.ValidatePasswordPolicy(userName, password) is null;
    }

    private async Task<bool> ConfirmAsync(string message)
    {
        try
        {
            return await JSRuntime.InvokeAsync<bool>("confirm", message);
        }
        catch
        {
            return true;
        }
    }

    private static MemberEntity CloneMember(MemberEntity source) =>
        new()
        {
            Id = source.Id,
            UserName = source.UserName,
            DisplayName = source.DisplayName,
            Role = source.Role,
            IsActive = source.IsActive,
            CreatedUtc = source.CreatedUtc,
            LastLoginUtc = source.LastLoginUtc,
            PasswordHash = source.PasswordHash,
            FailedLoginCount = source.FailedLoginCount,
            LastFailedLoginUtc = source.LastFailedLoginUtc,
            LockoutUntilUtc = source.LockoutUntilUtc,
            LastFailedLoginReason = source.LastFailedLoginReason,
            LastFailedLoginIp = source.LastFailedLoginIp,
            PasswordChangedUtc = source.PasswordChangedUtc,
            MustChangePassword = source.MustChangePassword,
            TwoFactorEnabled = source.TwoFactorEnabled,
            TwoFactorSecret = source.TwoFactorSecret,
            TwoFactorEnabledUtc = source.TwoFactorEnabledUtc,
            EmailAddress = source.EmailAddress,
            EmailConfirmedUtc = source.EmailConfirmedUtc
        };

    private async Task LoadSelectedMemberSecurityAsync()
    {
        _loginAttempts.Clear();

        if (_selectedMember is null)
        {
            return;
        }

        var attempts = await MemberAdministrationService.GetRecentLoginAttemptsAsync(_selectedMember.UserName, 10);
        _loginAttempts.AddRange(attempts);
    }

    private bool IsLockActionDisabled() =>
        _selectedMember is null ||
        IsCurrentUserSelected() ||
        (_selectedMember.LockoutUntilUtc is not null && _selectedMember.LockoutUntilUtc > DateTime.UtcNow);

    private bool IsUnlockActionDisabled() =>
        _selectedMember is null ||
        IsCurrentUserSelected() ||
        (_selectedMember.LockoutUntilUtc is null || _selectedMember.LockoutUntilUtc <= DateTime.UtcNow);

    private bool IsDisableSelectedMemberTwoFactorDisabled() =>
        _selectedMember is null || _selectedMember.TwoFactorEnabled != true;

    private async Task LockSelectedMemberAsync()
    {
        if (_selectedMember is null || IsCurrentUserSelected())
        {
            return;
        }

        ClearMessage();

        if (!await ConfirmAsync(Language.T($"{_selectedMember.UserName} 사용자 계정을 잠그시겠습니까?", $"Lock the account for {_selectedMember.UserName}?")))
        {
            return;
        }

        try
        {
            await MemberAdministrationService.LockMemberAsync(_selectedMember.Id, "manual admin lock");
            SetSuccess(Language.T("계정을 잠갔습니다.", "The account has been locked."));
            await LoadMembersAsync();
            await LoadSelectedMemberSecurityAsync();
        }
        catch (Exception ex)
        {
            SetExceptionError(ex, "member lock");
        }
    }

    private async Task UnlockSelectedMemberAsync()
    {
        if (_selectedMember is null || IsCurrentUserSelected())
        {
            return;
        }

        ClearMessage();

        if (!await ConfirmAsync(Language.T($"{_selectedMember.UserName} 사용자 계정의 잠금을 해제하시겠습니까?", $"Unlock the account for {_selectedMember.UserName}?")))
        {
            return;
        }

        try
        {
            await MemberAdministrationService.UnlockMemberAsync(_selectedMember.Id);
            SetSuccess(Language.T("계정 잠금을 해제했습니다.", "The account has been unlocked."));
            await LoadMembersAsync();
            await LoadSelectedMemberSecurityAsync();
        }
        catch (Exception ex)
        {
            SetExceptionError(ex, "member unlock");
        }
    }

    private async Task DisableSelectedMemberTwoFactorAsync()
    {
        if (_selectedMember is null)
        {
            return;
        }

        ClearMessage();

        if (!await ConfirmAsync(Language.T($"{_selectedMember.UserName} 사용자의 2차 인증을 해제하시겠습니까?", $"Disable two-factor authentication for {_selectedMember.UserName}?")))
        {
            return;
        }

        try
        {
            await MemberTwoFactorService.DisableAsync(_selectedMember.Id);
            SetSuccess(Language.T("2차 인증을 해제했습니다.", "Two-factor authentication has been disabled."));
            await LoadMembersAsync();
            await LoadSelectedMemberSecurityAsync();
        }
        catch (Exception ex)
        {
            SetExceptionError(ex, "two-factor disable");
        }
    }

    private void SetExceptionError(Exception exception, string operation)
    {
        var feedback = MemberAuthFeedback.FromException(exception, Language);
        if (feedback.IsUnexpected)
        {
            Logger.LogWarning("Admin member operation {Operation} failed ({ErrorType}).", operation, exception.GetType().Name);
        }

        SetError(feedback.Message);
    }

    private void SetSuccess(string message)
    {
        _message = message;
        _isError = false;
    }

    private void SetError(string message)
    {
        _message = message;
        _isError = true;
    }

    private void ClearMessage()
    {
        _message = null;
        _isError = false;
    }
}
