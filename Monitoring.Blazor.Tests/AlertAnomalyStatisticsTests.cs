using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class AlertAnomalyStatisticsTests
{
    [Fact]
    public void RollingHistory_ReturnsPopulationMeanAndStandardDeviation()
    {
        var history = new RollingMetricHistory();
        foreach (var value in new[] { 1d, 3, 5, 7 })
        {
            history.Enqueue(value);
        }
        var stats = history.GetStats();

        Assert.Equal(4, stats.Mean, 10);
        Assert.Equal(Math.Sqrt(5), stats.StdDev, 10);
    }

    [Fact]
    public void RollingHistory_ReturnsZeroesForAnEmptyHistory()
    {
        var stats = new RollingMetricHistory().GetStats();

        Assert.Equal((0d, 0d), stats);
    }

    [Fact]
    public void RollingHistory_ReturnsZeroDeviationForConstantHistory()
    {
        var history = new RollingMetricHistory();
        history.Enqueue(12.5);
        history.Enqueue(12.5);
        history.Enqueue(12.5);
        var stats = history.GetStats();

        Assert.Equal(12.5, stats.Mean, 10);
        Assert.Equal(0, stats.StdDev, 10);
    }
}
