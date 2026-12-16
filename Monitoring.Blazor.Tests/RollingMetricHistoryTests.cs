using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class RollingMetricHistoryTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    [InlineData(120)]
    public void RollingStatisticsMatchRecalculationAcrossAddsAndEvictions(int windowSize)
    {
        var history = new RollingMetricHistory();
        var reference = new Queue<double>();

        for (var index = 0; index < 2_000; index++)
        {
            var value = 50 + (Math.Sin(index * 0.17) * 40) + ((index % 13) * 0.01);
            history.Enqueue(value);
            reference.Enqueue(value);
            if (reference.Count > windowSize)
            {
                Assert.Equal(reference.Dequeue(), history.Dequeue());
            }

            Assert.Equal(reference.Count, history.Count);
            var expected = Recalculate(reference);
            var actual = history.GetStats();
            Assert.InRange(Math.Abs(expected.Mean - actual.Mean), 0, 1e-9);
            Assert.InRange(Math.Abs(expected.StdDev - actual.StdDev), 0, 1e-8);
        }
    }

    [Fact]
    public void RemovingEveryValueResetsStatisticsBeforeNextWindow()
    {
        var history = new RollingMetricHistory();
        history.Enqueue(10);
        history.Enqueue(20);

        Assert.Equal(10, history.Dequeue());
        Assert.Equal(20, history.Dequeue());
        Assert.Equal((0d, 0d), history.GetStats());

        history.Enqueue(7);

        Assert.Equal((7d, 0d), history.GetStats());
    }

    private static (double Mean, double StdDev) Recalculate(IEnumerable<double> values)
    {
        var count = 0;
        var mean = 0d;
        var squaredDeviationTotal = 0d;
        foreach (var value in values)
        {
            count++;
            var delta = value - mean;
            mean += delta / count;
            squaredDeviationTotal += delta * (value - mean);
        }

        return count == 0 ? (0, 0) : (mean, Math.Sqrt(squaredDeviationTotal / count));
    }
}
