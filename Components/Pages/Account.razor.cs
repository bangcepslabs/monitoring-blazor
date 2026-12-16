using System.Security.Claims;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class Account
{
    private MemberAccountSummary? _currentMember;
    private string _currentDisplayName = string.Empty;
    private string _currentPassword = string.Empty;
    private string _newPassword = string.Empty;
    private string _confirmPassword = string.Empty;
    private string? _message;
    private bool _isError;

    private bool CanSaveProfile =>
        _currentMember is not null &&
        !string.IsNullOrWhiteSpace(_currentDisplayName) &&
        !string.Equals(_currentDisplayName.Trim(), _currentMember.DisplayName, StringComparison.Ordinal);

    private bool CanSubmitOwnPassword =>
        _currentMember is not null &&
        !string.IsNullOrWhiteSpace(_currentPassword) &&
        !string.IsNullOrWhiteSpace(_newPassword) &&
        !string.IsNullOrWhiteSpace(_confirmPassword) &&
        string.Equals(_newPassword, _confirmPassword, StringComparison.Ordinal) &&
        global::Monitoring.Blazor.Services.MemberAuthService.ValidatePasswordPolicy(_currentMember.UserName, _newPassword) is null;

    protected override async Task OnInitializedAsync()
    {
        var baseSecuritySettings = Configuration.GetSection("Monitoring:Security").Get<SecuritySettings>() ?? new SecuritySettings();
        _twoFactorGloballyEnabled = SecuritySettingsRepository.Load(baseSecuritySettings).TwoFactorEnabled;

        var authState = await AuthenticationStateProvider.GetAuthenticationStateAsync();
        var user = authState.User;
        var memberIdValue = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (long.TryParse(memberIdValue, out var memberId))
        {
            _currentMember = await MemberAuthService.GetAccountSummaryAsync(memberId);
            _currentDisplayName = _currentMember?.DisplayName ?? string.Empty;
            _currentSessionId = authState.User.FindFirstValue("sid");
            await LoadSecurityStateAsync();
        }
    }

    private async Task SaveMyProfileAsync()
    {
        ClearMessage();

        if (_currentMember is null)
        {
            SetError(Language.T("현재 사용자 정보를 불러오지 못했습니다.", "Could not load your account details."));
            return;
        }

        if (!CanSaveProfile)
        {
            SetError(Language.T("표시 이름을 입력하세요.", "Enter a display name."));
            return;
        }

        try
        {
            await MemberAdministrationService.UpdateDisplayNameAsync(_currentMember.Id, _currentDisplayName);
            _currentMember = _currentMember with { DisplayName = _currentDisplayName.Trim() };
            SetSuccess(Language.T("프로필을 수정했습니다.", "Your profile has been updated."));
        }
        catch (Exception ex)
        {
            SetExceptionError(ex, "profile update");
        }
    }

    private async Task ResetMyProfileFieldsAsync()
    {
        if (_currentMember is null)
        {
            return;
        }

        _currentDisplayName = _currentMember.DisplayName;
        ClearMessage();
        await InvokeAsync(StateHasChanged);
    }

    private async Task ChangeMyPasswordAsync()
    {
        ClearMessage();

        if (_currentMember is null)
        {
            SetError(Language.T("현재 사용자 정보를 불러오지 못했습니다.", "Could not load your account details."));
            return;
        }

        if (!CanSubmitOwnPassword)
        {
            SetError(Language.T("비밀번호 입력란과 비밀번호 정책을 확인하세요.", "Check the password fields and make sure the new password meets the requirements."));
            return;
        }

        try
        {
            await MemberAdministrationService.ChangeOwnPasswordAsync(_currentMember.UserName, _currentPassword, _newPassword);
            _currentPassword = string.Empty;
            _newPassword = string.Empty;
            _confirmPassword = string.Empty;
            SetSuccess(Language.T("비밀번호를 변경했습니다.", "Your password has been changed."));
            await LoadSecurityStateAsync();
        }
        catch (Exception ex)
        {
            SetExceptionError(ex, "password change");
        }
    }

    private void SetExceptionError(Exception exception, string operation)
    {
        var feedback = MemberAuthFeedback.FromException(exception, Language);
        if (feedback.IsUnexpected)
        {
            Logger.LogWarning("Account operation {Operation} failed ({ErrorType}).", operation, exception.GetType().Name);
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
