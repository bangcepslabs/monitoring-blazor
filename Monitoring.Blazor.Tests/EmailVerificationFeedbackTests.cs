using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class EmailVerificationFeedbackTests
{
    [Fact]
    public void FailureMessageDoesNotExposeBackendExceptionDetails()
    {
        var language = new LanguageState();

        var korean = EmailVerificationFeedback.Failed(language);
        language.SetLanguage("en");
        var english = language.Localize(korean);

        Assert.Equal("이메일을 인증하지 못했습니다. 링크를 다시 확인하거나 인증 메일을 요청하세요.", korean);
        Assert.Equal("The email could not be verified. Check the link or request a new verification email.", english);
        Assert.DoesNotContain("SQL", korean, StringComparison.OrdinalIgnoreCase);
    }
}
