using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class MonitoringSnapshotQueueTests
{
    [Fact]
    public void Enqueue_WhenFull_DropsOldestAndCountsDroppedSnapshots()
    {
        var queue = new MonitoringSnapshotQueue();
        for (var i = 0; i < MonitoringSnapshotQueue.BufferCapacity; i++)
        {
            Assert.True(queue.Enqueue(new MonitoringInfo { Hostname = $"node-{i}" }));
        }

        Assert.True(queue.Enqueue(new MonitoringInfo { Hostname = "newest" }));

        Assert.Equal(MonitoringSnapshotQueue.BufferCapacity, queue.PendingCount);
        Assert.Equal(1, queue.DroppedCount);
        Assert.True(queue.Reader.TryRead(out var oldestRetained));
        Assert.Equal("node-1", oldestRetained!.Hostname);
    }
}
