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
    public void RequestFailedMessageDoesNotExposeExceptionDetails()
    {
        var language = new LanguageState();

        var korean = PasswordResetFeedback.RequestFailed(language);
        language.SetLanguage("en");
        var english = language.Localize(korean);

        Assert.Equal("요청을 처리하지 못했습니다. 잠시 후 다시 시도하세요.", korean);
        Assert.Equal("The request could not be processed. Please try again later.", english);
        Assert.DoesNotContain("SQL", korean, StringComparison.OrdinalIgnoreCase);
    }
}
