namespace Monitoring.Blazor.Services;

public static class PasswordResetFeedback
{
    public static string RequestAccepted(LanguageState language) =>
        language.T("이메일 주소가 계정과 일치하면 재설정 이메일이 전송됩니다.", "If the email address matches an account, a reset email has been sent.");

    public static string RequestFailed(LanguageState language) =>
        language.T("요청을 처리하지 못했습니다. 잠시 후 다시 시도하세요.", "The request could not be processed. Please try again later.");
}
