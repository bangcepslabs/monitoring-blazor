using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class DatabaseInitializationHealthStateTests
{
    [Fact]
    public void ReadinessRequiresSuccessfulSchemaInitialization()
    {
        var state = new DatabaseInitializationHealthState();

        Assert.False(state.IsReady);
        Assert.Null(state.FailureType);

        state.MarkFailed(new InvalidOperationException("private database details"));

        Assert.False(state.IsReady);
        Assert.Equal(nameof(InvalidOperationException), state.FailureType);

        state.MarkSucceeded();

        Assert.True(state.IsReady);
        Assert.Null(state.FailureType);
    }

    [Fact]
    public async Task WaitUntilReadyAsyncCompletesWhenInitializationRecovers()
    {
        var state = new DatabaseInitializationHealthState();
        state.MarkFailed(new InvalidOperationException("temporary failure"));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(2));

        var waiting = state.WaitUntilReadyAsync(cancellation.Token);
        state.MarkSucceeded();

        await waiting;
    }

    [Fact]
    public async Task WaitUntilReadyAsyncCanBeCanceledDuringShutdown()
    {
        var state = new DatabaseInitializationHealthState();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => state.WaitUntilReadyAsync(cancellation.Token));
    }
}
