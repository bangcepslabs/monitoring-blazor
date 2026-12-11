using Microsoft.AspNetCore.WebUtilities;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class VerifyEmail
{
    private bool _isDone;
    private bool _isError;
    private string _message = string.Empty;

    protected override async Task OnInitializedAsync()
    {
        var uri = NavigationManager.ToAbsoluteUri(NavigationManager.Uri);
        var query = QueryHelpers.ParseQuery(uri.Query);
        var token = query.TryGetValue("token", out var tokenValue) ? tokenValue.ToString() : string.Empty;

        if (string.IsNullOrWhiteSpace(token))
        {
            _isError = true;
            _message = Language.T("인증 토큰이 없습니다.", "The verification token is missing.");
            _isDone = true;
            return;
        }

        try
        {
            var success = await MemberAccountRecoveryService.ConfirmEmailVerificationAsync(token);
            _isError = !success;
            _message = success
                ? Language.T("이메일 주소를 인증했습니다.", "Your email address has been verified.")
                : Language.T("인증 링크가 유효하지 않거나 만료되었습니다.", "The verification link is invalid or has expired.");
        }
        catch (Exception exception)
        {
            Logger.LogWarning("Email verification failed ({ErrorType}).", exception.GetType().Name);
            _isError = true;
            _message = EmailVerificationFeedback.Failed(Language);
        }

        _isDone = true;
    }
}
