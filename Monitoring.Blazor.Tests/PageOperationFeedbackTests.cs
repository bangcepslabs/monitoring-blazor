using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class PageOperationFeedbackTests
{
    [Theory]
    [InlineData(PageOperation.DashboardDataLoad, "대시보드 데이터를 불러오지 못했습니다. 새로고침 후 다시 시도하세요.")]
    [InlineData(PageOperation.IpLookup, "IP 정보를 조회하지 못했습니다. 잠시 후 다시 시도하세요.")]
    [InlineData(PageOperation.JavaLogRead, "Java 로그를 읽지 못했습니다. 파일 크기와 형식을 확인한 뒤 다시 시도하세요.")]
    public void UnexpectedFailureFeedbackUsesContextSpecificMessage(PageOperation operation, string expected)
    {
        var language = new LanguageState();

        var feedback = PageOperationFeedback.For(operation, language);

        Assert.Equal(expected, feedback);
    }
}
