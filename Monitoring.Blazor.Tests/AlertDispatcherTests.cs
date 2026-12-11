using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class AlertDispatcherTests
{
    [Fact]
    public void Enqueue_WhenCapacityIsReached_RejectsNewMessagesAndCountsDrops()
    {
        var dispatcher = new AlertDispatcher(NullLogger<AlertDispatcher>.Instance);
        var first = CreateMessage("first");
        var last = CreateMessage("last");

        for (var index = 0; index < AlertDispatcher.Capacity; index++)
        {
            Assert.True(dispatcher.Enqueue(index == 0 ? first : CreateMessage($"alert-{index}")));
        }

        Assert.False(dispatcher.Enqueue(last));
        Assert.Equal(1, dispatcher.DroppedCount);

        Assert.True(dispatcher.Reader.TryRead(out var firstRead));
        Assert.Equal(first, firstRead);
        Assert.Equal(AlertDispatcher.Capacity - 1, dispatcher.QueuedCount);
    }

    [Fact]
    public void Enqueue_WhenCapacityIsAvailable_PreservesMessagesInOrder()
    {
        var dispatcher = new AlertDispatcher(NullLogger<AlertDispatcher>.Instance);
        var first = CreateMessage("first");
        var second = CreateMessage("second");

        Assert.True(dispatcher.Enqueue(first));
        Assert.True(dispatcher.Enqueue(second));
        Assert.Equal(0, dispatcher.DroppedCount);

        Assert.True(dispatcher.Reader.TryRead(out var firstRead));
        Assert.True(dispatcher.Reader.TryRead(out var secondRead));
        Assert.Equal(first, firstRead);
        Assert.Equal(second, secondRead);
        Assert.Equal(0, dispatcher.QueuedCount);
    }

    private static AlertMessage CreateMessage(string hostname) => new(
        hostname,
        "127.0.0.1",
        "Windows",
        "CPU",
        95,
        80,
        "CPU threshold exceeded",
        AlertType.Threshold,
        DateTime.UtcNow);
}
