namespace Monitoring.Blazor.Services;

public readonly record struct MemberAuthFeedbackResult(string Message, bool IsUnexpected);

public static class MemberAuthFeedback
{
    public static MemberAuthFeedbackResult FromException(Exception exception, LanguageState language)
    {
        var message = exception is InvalidOperationException
            ? exception.Message switch
            {
                "Current password is invalid." => language.T("현재 비밀번호가 올바르지 않습니다.", "The current password is incorrect."),
                ActiveAdminInvariant.ViolationMessage => language.T("잠금 해제된 활성 관리자 계정은 최소 하나 이상 남아 있어야 합니다.", "At least one active, unlocked administrator account must remain."),
                "User name already exists." => language.T("이미 사용 중인 사용자 이름입니다.", "That user name is already in use."),
                "Two-factor setup has not been started." => language.T("2차 인증 설정을 먼저 시작하세요.", "Start two-factor setup before confirming it."),
                "Two-factor verification code is invalid." => language.T("인증 코드가 올바르지 않습니다. 다시 확인하세요.", "The verification code is invalid. Check it and try again."),
                "Password is required." => language.T("비밀번호를 입력하세요.", "Enter a password."),
                "Password must be at least 12 characters long." => language.T("비밀번호는 12자 이상이어야 합니다.", "Password must be at least 12 characters long."),
                "Password cannot contain whitespace." => language.T("비밀번호에 공백을 사용할 수 없습니다.", "Password cannot contain whitespace."),
                "Password must include at least one uppercase letter." => language.T("비밀번호에 대문자를 하나 이상 포함하세요.", "Password must include at least one uppercase letter."),
                "Password must include at least one lowercase letter." => language.T("비밀번호에 소문자를 하나 이상 포함하세요.", "Password must include at least one lowercase letter."),
                "Password must include at least one number." => language.T("비밀번호에 숫자를 하나 이상 포함하세요.", "Password must include at least one number."),
                "Password must include at least one special character." => language.T("비밀번호에 특수 문자를 하나 이상 포함하세요.", "Password must include at least one special character."),
                "Password cannot contain the user name." => language.T("비밀번호에 사용자 이름을 포함할 수 없습니다.", "Password cannot contain the user name."),
                _ => null
            }
            : null;

        return message is null
            ? new MemberAuthFeedbackResult(
                language.T("요청을 처리하지 못했습니다. 잠시 후 다시 시도하세요.", "The request could not be completed. Please try again."),
                IsUnexpected: true)
            : new MemberAuthFeedbackResult(message, IsUnexpected: false);
    }
}
