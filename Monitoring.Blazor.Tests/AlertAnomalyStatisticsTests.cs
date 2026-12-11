using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class AlertAnomalyStatisticsTests
{
    [Fact]
    public void ComputeStats_ReturnsPopulationMeanAndStandardDeviation()
    {
        var stats = AlertEvaluator.ComputeStats(new Queue<double>([1, 3, 5, 7]));

        Assert.Equal(4, stats.Mean, 10);
        Assert.Equal(Math.Sqrt(5), stats.StdDev, 10);
    }

    [Fact]
    public void ComputeStats_ReturnsZeroesForAnEmptyHistory()
    {
        var stats = AlertEvaluator.ComputeStats(new Queue<double>());

        Assert.Equal((0, 0), stats);
    }

    [Fact]
    public void ComputeStats_ReturnsZeroDeviationForConstantHistory()
    {
        var stats = AlertEvaluator.ComputeStats(new Queue<double>([12.5, 12.5, 12.5]));

        Assert.Equal(12.5, stats.Mean, 10);
        Assert.Equal(0, stats.StdDev, 10);
    }
}
