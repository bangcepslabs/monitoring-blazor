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
    }
}
