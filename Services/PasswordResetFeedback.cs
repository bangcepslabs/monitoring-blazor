namespace Monitoring.Blazor.Services;

public static class PasswordResetFeedback
{
    public static string RequestAccepted(LanguageState language) =>
        language.T("이메일 주소가 계정과 일치하면 재설정 이메일이 전송됩니다.", "If the email address matches an account, a reset email has been sent.");

}
