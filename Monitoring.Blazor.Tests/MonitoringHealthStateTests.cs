using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class MonitoringHealthStateTests
{
    [Fact]
    public void MarkSuccess_RecordsLastSuccessAndClearsNoData()
    {
        var state = new MonitoringHealthState();

        state.MarkSuccess("server-monitor");

        var snapshot = state.Get("server-monitor");
        Assert.NotNull(snapshot.LastSuccessUtc);
        Assert.Null(snapshot.LastFailureUtc);
        Assert.Null(snapshot.LastError);
        Assert.False(snapshot.HasUnresolvedFailure);
    }

    [Fact]
    public void MarkFailure_RecordsExceptionTypeWithoutLosingLastSuccess()
    {
        var state = new MonitoringHealthState();
        state.MarkSuccess("server-monitor");
        state.MarkFailure("server-monitor", new InvalidOperationException("collector unavailable"));

        var snapshot = state.Get("server-monitor");
        Assert.NotNull(snapshot.LastSuccessUtc);
        Assert.NotNull(snapshot.LastFailureUtc);
        Assert.Equal(nameof(InvalidOperationException), snapshot.LastError);
        Assert.True(snapshot.HasUnresolvedFailure);
    }

    [Fact]
    public void MarkSuccess_ResolvesWorkerFailureWhileKeepingItsHistory()
    {
        var state = new MonitoringHealthState();
        state.MarkFailure("snapshot-persistence", new InvalidOperationException("database unavailable"));

        state.MarkSuccess("snapshot-persistence");

        var snapshot = state.Get("snapshot-persistence");
        Assert.NotNull(snapshot.LastFailureUtc);
        Assert.NotNull(snapshot.LastSuccessUtc);
        Assert.Equal(nameof(InvalidOperationException), snapshot.LastError);
        Assert.False(snapshot.HasUnresolvedFailure);
    }

    [Fact]
    public void IsReady_ReturnsOnlyFreshSuccessWithoutUnresolvedFailure()
    {
        var state = new MonitoringHealthState();

        Assert.False(state.IsReady("server-monitor", TimeSpan.FromMinutes(1)));

        state.MarkSuccess("server-monitor");
        Assert.True(state.IsReady("server-monitor", TimeSpan.FromMinutes(1)));

        state.MarkFailure("server-monitor", new InvalidOperationException("private connection details"));
        Assert.Equal(nameof(InvalidOperationException), state.Get("server-monitor").LastError);
        Assert.True(state.Get("server-monitor").HasUnresolvedFailure);
        Assert.False(state.IsReady("server-monitor", TimeSpan.FromMinutes(1)));

        state.MarkSuccess("server-monitor");

        Assert.True(state.IsReady("server-monitor", TimeSpan.FromMinutes(1)));
    }
}
