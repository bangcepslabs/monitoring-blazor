using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class WorkerRetryDelayPolicyTests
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
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), WorkerRetryDelayPolicy.ForFailure(failures));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ForFailure_RejectsNonPositiveFailureCount(int failures)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WorkerRetryDelayPolicy.ForFailure(failures));
    }

    [Theory]
    [InlineData(1, 10)]
    [InlineData(2, 20)]
    [InlineData(3, 40)]
    [InlineData(4, 80)]
    public void ForFailure_UsesExponentialDelayWithCustomBaseAndFiveMinuteCap(int failures, int expectedMilliseconds)
    {
        Assert.Equal(
            TimeSpan.FromMilliseconds(expectedMilliseconds),
            WorkerRetryDelayPolicy.ForFailure(failures, TimeSpan.FromMilliseconds(10)));
    }

    [Fact]
    public void ForFailure_CustomBaseDelay_IsCappedAtFiveMinutes()
    {
        Assert.Equal(
            TimeSpan.FromMinutes(5),
            WorkerRetryDelayPolicy.ForFailure(20, TimeSpan.FromMilliseconds(10)));
    }

    [Fact]
    public void ForFailure_RejectsNonPositiveCustomBaseDelay()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WorkerRetryDelayPolicy.ForFailure(1, TimeSpan.Zero));
    }
}
