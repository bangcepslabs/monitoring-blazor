using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class OutboxWorkerRetryDelayTests
{
    [Theory]
    [InlineData(1, 5)]
    [InlineData(2, 10)]
    [InlineData(3, 20)]
    [InlineData(4, 40)]
    [InlineData(5, 80)]
    [InlineData(6, 160)]
    [InlineData(7, 300)]
    [InlineData(20, 300)]
    public void ForFailure_UsesExponentialDelayWithFiveMinuteCap(int failures, int expectedSeconds)
    {
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), OutboxWorkerRetryDelay.ForFailure(failures));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ForFailure_RejectsNonPositiveFailureCount(int failures)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => OutboxWorkerRetryDelay.ForFailure(failures));
    }
}
