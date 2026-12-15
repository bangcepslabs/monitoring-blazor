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
    private string? _twoFactorSetupSecret;
    private string _twoFactorCode = string.Empty;
    private string? _currentSessionId;
    private readonly List<MemberSessionSummary> _sessions = new();
    private int _currentSessionPage = 1;
    private int _totalSessionCount;
    private readonly List<string> _recoveryCodes = new();
    private string? _message;
    private bool _isError;
    private string? _twoFactorQrCodeDataUrl;
    private bool _twoFactorGloballyEnabled = true;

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

    private async Task BeginTwoFactorSetupAsync()
    {
        ClearMessage();

        if (!_twoFactorGloballyEnabled)
        {
            SetError(Language.T("관리자가 2차 인증을 비활성화했습니다.", "Two-factor authentication is disabled by an administrator."));
            return;
        }

        if (_currentMember is null)
        {
            SetError(Language.T("현재 사용자 정보를 불러오지 못했습니다.", "Could not load your account details."));
            return;
        }

        try
        {
            _twoFactorSetupSecret = await MemberTwoFactorService.BeginSetupAsync(_currentMember.Id);
            _twoFactorQrCodeDataUrl = MemberTwoFactorService.GenerateQrCodeDataUrl(_currentMember.UserName, _twoFactorSetupSecret);
            _twoFactorCode = string.Empty;
            _recoveryCodes.Clear();
            SetSuccess(Language.T("2차 인증 설정을 시작했습니다. QR 코드를 스캔하거나 설정 키를 인증 앱에 입력하세요.", "Two-factor setup has started. Scan the QR code or enter the setup key in your authenticator app."));
        }
        catch (Exception ex)
        {
            SetExceptionError(ex, "two-factor setup");
        }
    }

    private async Task ConfirmTwoFactorSetupAsync()
    {
        ClearMessage();

        if (!_twoFactorGloballyEnabled)
        {
            SetError(Language.T("관리자가 2차 인증을 비활성화했습니다.", "Two-factor authentication is disabled by an administrator."));
            return;
        }

        if (_currentMember is null || string.IsNullOrWhiteSpace(_twoFactorSetupSecret))
        {
            SetError(Language.T("2차 인증 설정을 먼저 시작하세요.", "Start two-factor setup before confirming it."));
            return;
        }

        try
        {
            await MemberTwoFactorService.EnableAsync(_currentMember.Id, _twoFactorCode);
            _twoFactorSetupSecret = null;
            _twoFactorQrCodeDataUrl = null;
            _twoFactorCode = string.Empty;
            await ReloadCurrentMemberAsync();
            SetSuccess(Language.T("2차 인증을 설정했습니다.", "Two-factor authentication has been enabled."));
        }
        catch (Exception ex)
        {
            SetExceptionError(ex, "two-factor confirmation");
        }
    }

    private async Task DisableTwoFactorAsync()
    {
        ClearMessage();

        if (!_twoFactorGloballyEnabled)
        {
            SetError(Language.T("관리자가 2차 인증을 비활성화했습니다.", "Two-factor authentication is disabled by an administrator."));
            return;
        }

        if (_currentMember is null || _currentMember.TwoFactorEnabled != true)
        {
            return;
        }

        try
        {
            await MemberTwoFactorService.DisableAsync(_currentMember.Id);
            _twoFactorSetupSecret = null;
            _twoFactorQrCodeDataUrl = null;
            _twoFactorCode = string.Empty;
            _recoveryCodes.Clear();
            await ReloadCurrentMemberAsync();
            SetSuccess(Language.T("2차 인증을 해제했습니다.", "Two-factor authentication has been disabled."));
        }
        catch (Exception ex)
        {
            SetExceptionError(ex, "two-factor disable");
        }
    }

    private async Task RevokeSessionAsync(long sessionRecordId)
    {
        if (_currentMember is null)
        {
            return;
        }

        try
        {
            await MemberSessionService.RevokeSessionAsync(_currentMember.Id, sessionRecordId, "revoked by user");
            await LoadSecurityStateAsync();
            SetSuccess(Language.T("세션을 해지했습니다.", "The session has been revoked."));
        }
        catch (Exception ex)
        {
            SetExceptionError(ex, "session revoke");
        }
    }

    private async Task RevokeOtherSessionsAsync()
    {
        if (_currentMember is null)
        {
            return;
        }

        try
        {
            await MemberSessionService.RevokeOtherSessionsAsync(_currentMember.Id, _currentSessionId, "revoked by user");
            await LoadSecurityStateAsync();
            SetSuccess(Language.T("다른 세션을 모두 해지했습니다.", "All other sessions have been revoked."));
        }
        catch (Exception ex)
        {
            SetExceptionError(ex, "session revoke");
        }
    }

    private async Task GenerateRecoveryCodesAsync()
    {
        ClearMessage();

        if (!_twoFactorGloballyEnabled)
        {
            SetError(Language.T("관리자가 2차 인증을 비활성화했습니다.", "Two-factor authentication is disabled by an administrator."));
            return;
        }

        if (_currentMember is null || _currentMember.TwoFactorEnabled != true)
        {
            SetError(Language.T("복구 코드를 만들기 전에 2차 인증을 설정하세요.", "Enable two-factor authentication before generating recovery codes."));
            return;
        }

        try
        {
            _recoveryCodes.Clear();
            _recoveryCodes.AddRange(await MemberTwoFactorService.GenerateRecoveryCodesAsync(_currentMember.Id));
            SetSuccess(Language.T("복구 코드를 생성했습니다. 다시 표시되지 않으니 지금 안전한 곳에 저장하세요.", "Recovery codes have been generated. Save them now; they will not be shown again."));
        }
        catch (Exception ex)
        {
            SetExceptionError(ex, "recovery code generation");
        }
    }

    private async Task LoadSecurityStateAsync()
    {
        if (_currentMember is null)
        {
            return;
        }

        _sessions.Clear();
        var page = await MemberSessionService.GetActiveSessionsAsync(
            _currentMember.Id,
            _currentSessionId,
            _currentSessionPage,
            DashboardHostPagination.PageSize);
        _sessions.AddRange(page.Sessions);
        _totalSessionCount = page.TotalCount;
        _currentSessionPage = page.CurrentPage;
    }

    private async Task SetSessionPageAsync(int page)
    {
        _currentSessionPage = DashboardHostPagination.NormalizePage(page, _totalSessionCount);
        await LoadSecurityStateAsync();
    }

    private async Task ReloadCurrentMemberAsync()
    {
        if (_currentMember is null)
        {
            return;
        }

        _currentMember = await MemberAuthService.GetAccountSummaryAsync(_currentMember.Id);
        _currentDisplayName = _currentMember?.DisplayName ?? string.Empty;
        await LoadSecurityStateAsync();
    }

    private bool IsTwoFactorSetupDisabled() => !_twoFactorGloballyEnabled || _currentMember is null || _currentMember.TwoFactorEnabled == true;

    private bool IsDisableTwoFactorDisabled() => !_twoFactorGloballyEnabled || _currentMember is null || _currentMember.TwoFactorEnabled != true;

    private bool IsGenerateRecoveryDisabled() => !_twoFactorGloballyEnabled || _currentMember is null || _currentMember.TwoFactorEnabled != true;

    private string? _twoFactorOtpUri =>
        _currentMember is null || string.IsNullOrWhiteSpace(_twoFactorSetupSecret)
            ? null
            : MemberTwoFactorService.GenerateOtpUri(_currentMember.UserName, _twoFactorSetupSecret);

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
