using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class MonitoringSnapshotQueueTests
{
    [Fact]
    public void BufferCapacity_CoversAtLeastOneSnapshotPerAllowedHost()
    {
        Assert.True(MonitoringSnapshotQueue.BufferCapacity >= MonitorStateService.MaxHostCount);
    }

    [Fact]
    public void Enqueue_PreservesTheSnapshotCollectionTime()
    {
        var queue = new MonitoringSnapshotQueue();
        var collectedUtc = new DateTime(2026, 12, 11, 3, 15, 0, DateTimeKind.Utc);

        Assert.True(queue.Enqueue(new MonitoringInfo { Hostname = "node-1" }, collectedUtc));
        Assert.True(queue.Reader.TryRead(out var item));

        Assert.Equal(collectedUtc, item!.CollectedUtc);
        Assert.Equal("node-1", item.Info.Hostname);
    }

    [Fact]
    public void Enqueue_WhenFull_DropsOldestAndCountsDroppedSnapshots()
    {
        var queue = new MonitoringSnapshotQueue();
        for (var i = 0; i < MonitoringSnapshotQueue.BufferCapacity; i++)
        {
            Assert.True(queue.Enqueue(new MonitoringInfo { Hostname = $"node-{i}" }, DateTime.UtcNow));
        }

        Assert.True(queue.Enqueue(new MonitoringInfo { Hostname = "newest" }, DateTime.UtcNow));

        Assert.Equal(MonitoringSnapshotQueue.BufferCapacity, queue.PendingCount);
        Assert.Equal(1, queue.DroppedCount);
        Assert.True(queue.Reader.TryRead(out var oldestRetained));
        Assert.Equal("node-1", oldestRetained!.Info.Hostname);
    }
}
