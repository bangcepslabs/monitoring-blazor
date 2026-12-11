using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class MemberAuthFeedbackTests
{
    [Fact]
    public void UnknownExceptionIsReplacedWithGenericFeedback()
    {
        var language = new LanguageState();

        var feedback = MemberAuthFeedback.FromException(
            new InvalidOperationException("SQL connection failed at C:\\private\\database.db"),
            language);

        Assert.True(feedback.IsUnexpected);
        Assert.Equal("요청을 처리하지 못했습니다. 잠시 후 다시 시도하세요.", feedback.Message);
        Assert.DoesNotContain("SQL", feedback.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("database.db", feedback.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void KnownAccountRuleIsTranslatedWithoutExposingExceptionText()
    {
        var language = new LanguageState();

        var feedback = MemberAuthFeedback.FromException(
            new InvalidOperationException("Current password is invalid."),
            language);

        Assert.False(feedback.IsUnexpected);
        Assert.Equal("현재 비밀번호가 올바르지 않습니다.", feedback.Message);
    }
}
