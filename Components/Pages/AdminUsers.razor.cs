using System.Security.Claims;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.JSInterop;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class AdminUsers : IDisposable
{
    private const int MaxMemberSearchLength = 200;
    private long? _currentMemberId;
    private readonly List<AdminMemberSummary> _members = new();
    private readonly List<AdminLoginAttemptSummary> _loginAttempts = new();
    private AdminMemberSummary? _selectedMember;
    private AdminMemberSummary? _selectedMemberOriginal;
    private string _searchText = string.Empty;
    private string SearchText
    {
        get => _searchText;
        set => _searchText = string.IsNullOrEmpty(value) || value.Length <= MaxMemberSearchLength
            ? value ?? string.Empty
            : value[..MaxMemberSearchLength];
    }
    private int _currentMemberPage = 1;
    private int _totalMemberCount;
    private CancellationTokenSource? _memberLoadCancellation;
    private CancellationTokenSource? _memberSearchCancellation;
    private CancellationTokenSource? _memberSecurityLoadCancellation;

    private string _newUserName = string.Empty;
    private string _newDisplayName = string.Empty;
    private string _newRole = "User";
    private string _newPasswordForCreate = string.Empty;
    private string _newPasswordConfirmForCreate = string.Empty;

    private string _selectedPassword = string.Empty;
    private string _selectedPasswordConfirm = string.Empty;
    private string _memberSortColumn = nameof(AdminMemberSummary.UserName);
    private bool _memberSortAscending = true;

    private string? _message;
    private bool _isError;

    private void ResetMemberPage() => _currentMemberPage = 1;

    private async Task QueueMemberSearchAsync()
    {
        _memberSearchCancellation?.Cancel();
        var cancellation = new CancellationTokenSource();
        _memberSearchCancellation = cancellation;
        ResetMemberPage();
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(250), cancellation.Token);
            if (!cancellation.IsCancellationRequested)
            {
                await LoadMembersAsync();
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(_memberSearchCancellation, cancellation))
            {
                _memberSearchCancellation = null;
            }

            cancellation.Dispose();
        }
    }

    private async Task SetMemberPage(int page)
    {
        _currentMemberPage = DashboardHostPagination.NormalizePage(page, _totalMemberCount);
        await LoadMembersAsync();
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
        _memberSearchCancellation?.Cancel();
        _memberLoadCancellation?.Cancel();
        using var cancellation = new CancellationTokenSource();
        _memberLoadCancellation = cancellation;
        try
        {
            var page = await MemberDirectoryService.GetMembersAsync(
                _searchText,
                _memberSortColumn,
                _memberSortAscending,
                _currentMemberPage,
                DashboardHostPagination.PageSize,
                cancellation.Token);
            if (cancellation.IsCancellationRequested)
            {
                return;
            }

            _members.Clear();
            _members.AddRange(page.Members);
            _totalMemberCount = page.TotalCount;
            _currentMemberPage = page.CurrentPage;

            if (_selectedMember is not null)
            {
                var refreshed = _members.FirstOrDefault(x => x.Id == _selectedMember.Id)
                    ?? await MemberDirectoryService.GetMemberSummaryAsync(_selectedMember.Id, cancellation.Token);
                if (refreshed is null)
                {
                    ClearSelection();
                }
                else
                {
                    _selectedMember = CloneMember(refreshed);
                    _selectedMemberOriginal = CloneMember(refreshed);
                    await LoadSelectedMemberSecurityAsync(cancellation.Token);
                }
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            _members.Clear();
            _totalMemberCount = 0;
            _currentMemberPage = 1;
            SetExceptionError(exception, "member list query");
        }
        finally
        {
            if (ReferenceEquals(_memberLoadCancellation, cancellation))
            {
                _memberLoadCancellation = null;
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
        _memberSecurityLoadCancellation?.Cancel();
        _memberSecurityLoadCancellation = null;
        _selectedMember = null;
        _selectedMemberOriginal = null;
        _selectedPassword = string.Empty;
        _selectedPasswordConfirm = string.Empty;
        _loginAttempts.Clear();
    }

    private bool IsSelected(long memberId) => _selectedMember?.Id == memberId;

    private bool IsCurrentUserSelected() => _currentMemberId.HasValue && _selectedMember?.Id == _currentMemberId.Value;

    private async Task SetMemberSortAsync(string column)
    {
        ResetMemberPage();
        if (string.Equals(_memberSortColumn, column, StringComparison.Ordinal))
        {
            _memberSortAscending = !_memberSortAscending;
        }
        else
        {
            _memberSortColumn = column;
            _memberSortAscending = true;
        }

        await LoadMembersAsync();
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
            return false;
        }
    }

    private static AdminMemberSummary CloneMember(AdminMemberSummary source) =>
        new()
        {
            Id = source.Id,
            UserName = source.UserName,
            DisplayName = source.DisplayName,
            Role = source.Role,
            IsActive = source.IsActive,
            FailedLoginCount = source.FailedLoginCount,
            LastFailedLoginUtc = source.LastFailedLoginUtc,
            LockoutUntilUtc = source.LockoutUntilUtc,
            TwoFactorEnabled = source.TwoFactorEnabled,
            TwoFactorEnabledUtc = source.TwoFactorEnabledUtc
        };

    private async Task LoadSelectedMemberSecurityAsync(CancellationToken cancellationToken = default)
    {
        _memberSecurityLoadCancellation?.Cancel();
        _memberSecurityLoadCancellation = null;
        _loginAttempts.Clear();

        var member = _selectedMember;
        if (member is null)
        {
            return;
        }

        using var requestCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _memberSecurityLoadCancellation = requestCancellation;
        try
        {
            var attempts = await MemberDirectoryService.GetRecentLoginAttemptsAsync(member.UserName, 10, requestCancellation.Token);
            if (!requestCancellation.IsCancellationRequested && _selectedMember?.Id == member.Id)
            {
                _loginAttempts.AddRange(attempts);
            }
        }
        catch (OperationCanceledException) when (requestCancellation.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(_memberSecurityLoadCancellation, requestCancellation))
            {
                _memberSecurityLoadCancellation = null;
            }
        }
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

    public void Dispose()
    {
        _memberSearchCancellation?.Cancel();
        _memberLoadCancellation?.Cancel();
        _memberSecurityLoadCancellation?.Cancel();
        _memberSecurityLoadCancellation = null;
    }
}
