using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class AsyncDebouncerTests
{
    [Fact]
    public async Task ScheduleAsync_CancelsOlderWorkAndRunsOnlyLatestCallback()
    {
        using var debouncer = new AsyncDebouncer(TimeSpan.FromMilliseconds(30));
        var firstCallbackCount = 0;
        var latestCallbackCount = 0;

        var first = debouncer.ScheduleAsync(_ =>
        {
            firstCallbackCount++;
            return Task.CompletedTask;
        });
        var latest = debouncer.ScheduleAsync(_ =>
        {
            latestCallbackCount++;
            return Task.CompletedTask;
        });

        Assert.True(debouncer.IsPending);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        await latest;

        Assert.False(debouncer.IsPending);
        Assert.Equal(0, firstCallbackCount);
        Assert.Equal(1, latestCallbackCount);
    }

    [Fact]
    public async Task Cancel_PreventsPendingCallbackFromRunning()
    {
        using var debouncer = new AsyncDebouncer(TimeSpan.FromMilliseconds(30));
        var callbackCount = 0;
        var pending = debouncer.ScheduleAsync(_ =>
        {
            callbackCount++;
            return Task.CompletedTask;
        });

        Assert.True(debouncer.IsPending);
        debouncer.Cancel();

        Assert.False(debouncer.IsPending);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(0, callbackCount);
    }
}
