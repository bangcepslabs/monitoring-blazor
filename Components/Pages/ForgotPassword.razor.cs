using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class ForgotPassword
{
    private string _emailAddress = string.Empty;
    private string? _message;
    private bool _isError;
    private bool _emailResetEnabled;

    protected override void OnInitialized()
    {
        var baseSettings = Configuration.GetSection("Monitoring:Email").Get<EmailSettings>() ?? new EmailSettings();
        var emailSettings = EmailSettingsRepository.Load(baseSettings);
        _emailResetEnabled = emailSettings.Enabled && emailSettings.PasswordResetEnabled;
    }

    private async Task RequestResetAsync()
    {
        ClearMessage();

        if (!_emailResetEnabled)
        {
            SetError(Language.T("이메일 비밀번호 재설정이 비활성화되어 있습니다. 관리자에게 문의하세요.", "Email-based password reset is disabled. Please contact an administrator."));
            return;
        }

        if (string.IsNullOrWhiteSpace(_emailAddress))
        {
            SetError(Language.T("이메일 주소를 입력하세요.", "Please enter your email address."));
            return;
        }

        try
        {
            var (token, _, emailAddress, displayName) = await MemberAuthService.CreatePasswordResetRequestByEmailAsync(_emailAddress);
            var resetUrl = NavigationManager.ToAbsoluteUri($"/reset-password?token={Uri.EscapeDataString(token)}").ToString();
            await EmailSenderService.SendPasswordResetEmailAsync(emailAddress, resetUrl, displayName);
            SetSuccess(PasswordResetFeedback.RequestAccepted(Language));
        }
        catch (InvalidOperationException ex) when (
            string.Equals(ex.Message, "Member not found.", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(ex.Message, "Please wait a few minutes before requesting another reset link.", StringComparison.OrdinalIgnoreCase))
        {
            SetSuccess(PasswordResetFeedback.RequestAccepted(Language));
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Password reset request failed.");
            SetError(PasswordResetFeedback.RequestFailed(Language));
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
