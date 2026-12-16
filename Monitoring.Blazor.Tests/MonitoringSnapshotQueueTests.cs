using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Microsoft.Data.Sqlite;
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
    public async Task Enqueue_PreservesTheSnapshotCollectionTime()
    {
        var queue = MonitoringSnapshotQueueTestFactory.Create();
        var collectedUtc = new DateTime(2026, 12, 11, 3, 15, 0, DateTimeKind.Utc);

        Assert.True(await queue.EnqueueAsync(new MonitoringInfo { Hostname = "node-1" }, collectedUtc));
        var item = Assert.Single(await queue.ReadBatchAsync(1, CancellationToken.None));

        Assert.Equal(collectedUtc, item!.CollectedUtc);
        Assert.Equal("node-1", item.Info.Hostname);
    }

    [Fact]
    public async Task Enqueue_WhenFull_DropsOldestAndCountsDroppedSnapshots()
    {
        var queue = MonitoringSnapshotQueueTestFactory.Create();
        for (var i = 0; i < MonitoringSnapshotQueue.BufferCapacity; i++)
        {
            Assert.True(await queue.EnqueueAsync(new MonitoringInfo { Hostname = $"node-{i}" }, DateTime.UtcNow));
        }

        Assert.True(await queue.EnqueueAsync(new MonitoringInfo { Hostname = "newest" }, DateTime.UtcNow));

        Assert.Equal(MonitoringSnapshotQueue.BufferCapacity, queue.PendingCount);
        Assert.Equal(1, queue.DroppedCount);
        var oldestRetained = Assert.Single(await queue.ReadBatchAsync(1, CancellationToken.None));
        Assert.Equal("node-1", oldestRetained!.Info.Hostname);
    }

    [Fact]
    public async Task PendingSnapshots_AreRestoredAfterQueueRecreation()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"opseye-snapshot-queue-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var databasePath = Path.Combine(directory, "queue.db");
            var firstQueue = new MonitoringSnapshotQueue(new SqliteMonitoringSnapshotQueueStore(databasePath));
            var collectedUtc = new DateTime(2026, 12, 11, 3, 15, 0, DateTimeKind.Utc);

            Assert.True(await firstQueue.EnqueueAsync(new MonitoringInfo { Hostname = "node-1" }, collectedUtc));
            Assert.Equal(1, firstQueue.PendingCount);

            var firstRecoveryQueue = new MonitoringSnapshotQueue(new SqliteMonitoringSnapshotQueueStore(databasePath));
            var claimedBeforeSecondCrash = Assert.Single(await firstRecoveryQueue.ReadBatchAsync(10, CancellationToken.None));

            var restartedQueue = new MonitoringSnapshotQueue(new SqliteMonitoringSnapshotQueueStore(databasePath));
            var recovered = Assert.Single(await restartedQueue.ReadBatchAsync(10, CancellationToken.None));

            Assert.Equal("node-1", recovered.Info.Hostname);
            Assert.Equal(collectedUtc, recovered.CollectedUtc);
            Assert.Equal(0, restartedQueue.PendingCount);
            Assert.Equal(claimedBeforeSecondCrash.PersistenceId, recovered.PersistenceId);
            await restartedQueue.AcknowledgeAsync([recovered.PersistenceId], CancellationToken.None);
            Assert.Equal(0, restartedQueue.PendingCount);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task SqliteStore_PreservesClaimedBatchAndDropsOldestUnclaimedItemsAtCapacity()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"opseye-snapshot-queue-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var store = new SqliteMonitoringSnapshotQueueStore(Path.Combine(directory, "queue.db"));
            await store.InitializeAsync(CancellationToken.None);
            var first = CreateItem("first");
            var second = CreateItem("second");
            var third = CreateItem("third");
            var fourth = CreateItem("fourth");
            await store.EnqueueAsync(first, 2, CancellationToken.None);
            await store.EnqueueAsync(second, 2, CancellationToken.None);

            var claimed = Assert.Single(await store.ReadBatchAsync(1, CancellationToken.None));
            Assert.Equal(first.PersistenceId, claimed.PersistenceId);
            var thirdResult = await store.EnqueueAsync(third, 2, CancellationToken.None);
            Assert.Equal(0, thirdResult.DroppedCount);

            Assert.Equal(2, await store.DeleteAsync([first.PersistenceId], CancellationToken.None));
            var fourthResult = await store.EnqueueAsync(fourth, 2, CancellationToken.None);
            Assert.Equal(1, fourthResult.DroppedCount);
            var retained = await store.ReadBatchAsync(10, CancellationToken.None);

            Assert.Equal(["third", "fourth"], retained.Select(item => item.Info.Hostname));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task QueueReadiness_FailsOnSpoolWriteErrorAndRecoversAfterSuccessfulWrite()
    {
        var queue = MonitoringSnapshotQueueTestFactory.CreateRecoverable(out var store);
        var info = new MonitoringInfo { Hostname = "node-1" };

        Assert.False(await queue.EnqueueAsync(info, DateTime.UtcNow));
        Assert.False(queue.IsReady);

        store.ShouldFailWrites = false;
        Assert.True(await queue.EnqueueAsync(info, DateTime.UtcNow));
        Assert.True(queue.IsReady);
    }

    private static MonitoringSnapshotQueueItem CreateItem(string hostname) => new(
        new MonitoringInfo { Hostname = hostname },
        DateTime.UtcNow,
        Guid.NewGuid());
}
