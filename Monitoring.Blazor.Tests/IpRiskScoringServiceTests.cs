using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class IpRiskScoringServiceTests
{
    [Fact]
    public void Evaluate_ConfigProbeAddsConfiguredRiskWeight()
    {
        var result = IpRiskScoringService.Evaluate(new IpRiskScoreEvidence
        {
            RequestCount = 1,
            TotalRequestCount = 100,
            ConfigProbeCount = 1
        });

        Assert.Equal(70, result.Score);
        Assert.Equal("Block", result.RecommendedAction);
        Assert.Contains("설정 파일 접근 시도 (1)", result.Reasons);
    }

    [Fact]
    public void Evaluate_UsesAllowForBaselineObservationWithoutAttackEvidence()
    {
        var result = IpRiskScoringService.Evaluate(new IpRiskScoreEvidence
        {
            RequestCount = 2,
            TotalRequestCount = 10
        });

        Assert.Equal(2, result.Score);
        Assert.Equal("Allow", result.RecommendedAction);
        Assert.Equal(["기본 관찰 대상"], result.Reasons);
    }

    [Fact]
    public void Evaluate_CombinesProbeAndTrafficWeights()
    {
        var result = IpRiskScoringService.Evaluate(new IpRiskScoreEvidence
        {
            RequestCount = 50,
            TotalRequestCount = 100,
            RefererMissingCount = 40,
            ConfigProbeCount = 1
        });

        Assert.Equal(105, result.Score);
        Assert.Equal("Block", result.RecommendedAction);
        Assert.Equal(4, result.Reasons.Count);
        Assert.StartsWith("설정 파일 접근 시도", result.Reasons[0]);
        Assert.StartsWith("요청 수 증가", result.Reasons[1]);
        Assert.StartsWith("Referer 없음 비율 높음", result.Reasons[2]);
        Assert.StartsWith("전체 트래픽 비중 높음", result.Reasons[3]);
    }

    [Fact]
    public void Evaluate_BoardTrafficOverridesGenericMonitorRecommendation()
    {
        var result = IpRiskScoringService.Evaluate(new IpRiskScoreEvidence
        {
            RequestCount = 1,
            TotalRequestCount = 100,
            IsBot = true,
            Board200Count = 20,
            BoardUrlRatio = 0.5,
            TopBoardUrlCount = 10,
            TopBoardUrl = "/board/list"
        });

        Assert.Equal(30, result.Score);
        Assert.Equal("RateLimit", result.RecommendedAction);
        Assert.Contains(result.Reasons, reason => reason.StartsWith("게시판 URL 집중 접근", StringComparison.Ordinal));
    }

    [Fact]
    public void Evaluate_Http200RepeatOverridesLowRiskBotRecommendation()
    {
        var result = IpRiskScoringService.Evaluate(new IpRiskScoreEvidence
        {
            RequestCount = 1,
            TotalRequestCount = 100,
            IsBot = true,
            PeakSameUrlRequestsPerFiveMinutes = 10,
            Http200RepeatUrlCount = 20,
            DominantUrlRatio = 0.7,
            TopUrl = "/board/list",
            Top200Url = "/board/list"
        });

        Assert.Equal(28, result.Score);
        Assert.Equal("RateLimit", result.RecommendedAction);
    }
}
