namespace Monitoring.Blazor.Services;

public static class PasswordResetFeedback
{
    public static string RequestAccepted(LanguageState language) =>
        language.T("이메일 주소가 계정과 일치하면 재설정 이메일이 전송됩니다.", "If the email address matches an account, a reset email has been sent.");

    public static string ResetFailed(LanguageState language) =>
        language.T("비밀번호를 변경하지 못했습니다. 링크를 확인하거나 새 재설정 링크를 요청하세요.", "The password could not be changed. Check the link or request a new reset link.");

}

public static class EmailVerificationFeedback
{
    public static string Failed(LanguageState language) =>
        language.T("이메일을 인증하지 못했습니다. 링크를 다시 확인하거나 인증 메일을 요청하세요.", "The email could not be verified. Check the link or request a new verification email.");
}
