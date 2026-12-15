using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class LogParserFeedbackTests
{
    [Theory]
    [InlineData(LogParserOperation.ParsePreview, "로그 파일을 분석하지 못했습니다. 파일 크기와 형식을 확인한 뒤 다시 시도하세요.")]
    [InlineData(LogParserOperation.SaveAggregates, "분석 결과를 저장하지 못했습니다. 데이터베이스 연결을 확인하고 다시 시도하세요.")]
    [InlineData(LogParserOperation.WorkspaceQuery, "저장된 로그 결과를 불러오지 못했습니다. 새로고침 후 다시 시도하세요.")]
    [InlineData(LogParserOperation.Export, "로그 내보내기를 완료하지 못했습니다. 설정을 확인하고 다시 시도하세요.")]
    [InlineData(LogParserOperation.AiAnalysis, "AI 분석을 완료하지 못했습니다. 분석 서비스 설정과 연결을 확인하세요.")]
    public void UnexpectedFailureUsesFixedFeedback(LogParserOperation operation, string expected)
    {
        var feedback = LogParserFeedback.ForFailure(operation, new LanguageState());

        Assert.Equal(expected, feedback);
    }

    [Fact]
    public void PreviewAggregateLimitRemainsActionableWithoutCopyingExceptionText()
    {
        var feedback = LogParserFeedback.PreviewFailure(
            new LogAggregateLimitExceededException(IisLogPreviewService.MaxAggregateGroups),
            new LanguageState());

        Assert.Equal("날짜와 IP 조합이 500,000개를 넘었습니다. 파일을 나누어 다시 올려 주세요.", feedback);
        Assert.DoesNotContain("protect server memory", feedback, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PreviewLineLimitExplainsHowToRetry()
    {
        var language = new LanguageState();
        var feedback = LogParserFeedback.PreviewFailure(
            new LogLineLimitExceededException(IisLogPreviewService.MaxLineCharacters),
            language);

        Assert.Equal("로그 한 줄이 1,048,576자 제한을 초과해 분석할 수 없습니다. 파일 형식을 확인하거나 파일을 나누어 다시 시도하세요.", feedback);
        language.SetLanguage("en");
        Assert.Equal(
            "A log line exceeds the 1,048,576-character limit. Check the file format or split the file and try again.",
            language.Localize(feedback));
    }

    [Fact]
    public void AiFailureUsesStatusWithoutShowingResponseBody()
    {
        var feedback = LogParserFeedback.AiRequestFailure(503, new LanguageState());

        Assert.Equal("AI 분석 서비스를 사용할 수 없습니다. 설정과 연결 상태를 확인하세요.", feedback);
    }

    [Fact]
    public void ExportSuccessDoesNotExposeServerPath()
    {
        var apiMessage = LogExportSummary.Completed(1, 0.01);
        var feedback = LogParserFeedback.ExportResult(apiMessage, new LanguageState());

        Assert.Equal("Exported 1 file(s) (5xx ratio 1.00 %)", apiMessage);
        Assert.Equal("IIS 로그 내보내기가 완료되었습니다.", feedback);
        Assert.Contains("1 file", apiMessage, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("C:\\", apiMessage, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("C:\\private", feedback, StringComparison.OrdinalIgnoreCase);
    }
}
