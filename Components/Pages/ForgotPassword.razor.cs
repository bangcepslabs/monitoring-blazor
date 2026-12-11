using Microsoft.AspNetCore.WebUtilities;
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
        var uri = NavigationManager.ToAbsoluteUri(NavigationManager.Uri);
        var query = QueryHelpers.ParseQuery(uri.Query);
        if (query.TryGetValue("result", out var result))
        {
            switch (result.ToString())
            {
                case "requested":
                    SetSuccess(PasswordResetFeedback.RequestAccepted(Language));
                    break;
                case "failed":
                    SetError(PasswordResetFeedback.RequestFailed(Language));
                    break;
                case "disabled":
                    SetError(Language.T("이메일 비밀번호 재설정이 비활성화되어 있습니다. 관리자에게 문의하세요.", "Email-based password reset is disabled. Please contact an administrator."));
                    break;
                case "invalid":
                    SetError(Language.T("이메일 주소를 입력하세요.", "Please enter your email address."));
                    break;
            }
        }

        var baseSettings = Configuration.GetSection("Monitoring:Email").Get<EmailSettings>() ?? new EmailSettings();
        var emailSettings = EmailSettingsRepository.Load(baseSettings);
        _emailResetEnabled = emailSettings.Enabled && emailSettings.PasswordResetEnabled;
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

}
