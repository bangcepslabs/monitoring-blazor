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
