using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class PasswordResetFeedbackTests
{
    [Fact]
    public void RequestAcceptedMessageIsGenericAndLocalized()
    {
        var language = new LanguageState();

        var korean = PasswordResetFeedback.RequestAccepted(language);
        language.SetLanguage("en");
        var english = language.Localize(korean);

        Assert.Equal("이메일 주소가 계정과 일치하면 재설정 이메일이 전송됩니다.", korean);
        Assert.Equal("If the email address matches an account, a reset email has been sent.", english);
        Assert.DoesNotContain("user@example.com", korean, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ResetFailureMessageDoesNotExposeBackendExceptionDetails()
    {
        var language = new LanguageState();

        var korean = PasswordResetFeedback.ResetFailed(language);
        language.SetLanguage("en");
        var english = language.Localize(korean);

        Assert.Equal("비밀번호를 변경하지 못했습니다. 링크를 확인하거나 새 재설정 링크를 요청하세요.", korean);
        Assert.Equal("The password could not be changed. Check the link or request a new reset link.", english);
        Assert.DoesNotContain("SQL", korean, StringComparison.OrdinalIgnoreCase);
    }

}
