using Microsoft.AspNetCore.Components;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class ResetPassword
{
    [SupplyParameterFromQuery]
    public string? Token { get; set; }

    private string _token = string.Empty;
    private string _newPassword = string.Empty;
    private string _confirmPassword = string.Empty;
    private string? _message;
    private bool _isError;

    private bool CanSubmit =>
        !string.IsNullOrWhiteSpace(_token) &&
        !string.IsNullOrWhiteSpace(_newPassword) &&
        !string.IsNullOrWhiteSpace(_confirmPassword) &&
        string.Equals(_newPassword, _confirmPassword, StringComparison.Ordinal) &&
        MemberAuthService.ValidatePasswordPolicy(string.Empty, _newPassword) is null;

    protected override void OnInitialized()
    {
        if (!string.IsNullOrWhiteSpace(Token))
        {
            _token = Token;
        }
        else
        {
            _message = Language.T("비밀번호 재설정 링크가 없거나 유효하지 않습니다.", "The password reset link is missing or invalid.");
            _isError = true;
        }
    }

    private async Task ResetAsync()
    {
        ClearMessage();

        if (!CanSubmit)
        {
            SetError(Language.T("재설정 링크와 비밀번호 정책을 확인하세요.", "Check the reset link and make sure the new password meets the requirements."));
            return;
        }

        try
        {
            await MemberAccountRecoveryService.ResetPasswordWithTokenAsync(_token, _newPassword);
            _token = string.Empty;
            _newPassword = string.Empty;
            _confirmPassword = string.Empty;
            SetSuccess(Language.T("비밀번호를 변경했습니다. 이제 로그인할 수 있습니다.", "Your password has been changed. You can sign in now."));
        }
        catch (Exception exception)
        {
            Logger.LogWarning("Password reset confirmation failed ({ErrorType}).", exception.GetType().Name);
            SetError(PasswordResetFeedback.ResetFailed(Language));
        }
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
