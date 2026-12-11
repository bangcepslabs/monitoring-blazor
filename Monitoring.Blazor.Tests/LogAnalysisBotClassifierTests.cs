using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class LogAnalysisBotClassifierTests
{
    [Theory]
    [InlineData("Mozilla/5.0 (compatible; Googlebot/2.1)", "Googlebot", "search-engine")]
    [InlineData("ClaudeBot/1.0", "Claude", "ai")]
    [InlineData("Mozilla/5.0 (compatible; Yeti/1.1)", "Naver Yeti", "search-engine")]
    public void Classify_ReturnsExpectedBotIdentity(string userAgent, string expectedName, string expectedCategory)
    {
        var result = LogAnalysisBotClassifier.Classify(userAgent);

        Assert.Equal(expectedName, result?.Name);
        Assert.Equal(expectedCategory, result?.Category);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("-")]
    [InlineData("Mozilla/5.0 (compatible; ExampleCrawler/1.0)")]
    public void Classify_ReturnsNullForMissingOrUnknownUserAgent(string? userAgent)
    {
        Assert.Null(LogAnalysisBotClassifier.Classify(userAgent));
    }

    [Fact]
    public void IsSuspicious_DetectsKnownToolsButAllowsOrdinaryBrowserAgent()
    {
        Assert.True(LogAnalysisBotClassifier.IsSuspicious("python-requests/2.31.0"));
        Assert.False(LogAnalysisBotClassifier.IsSuspicious("Mozilla/5.0 (Windows NT 10.0; Win64; x64)"));
    }
}
