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

        Assert.True(await queue.EnqueueAsync(CreateValidInfo("node-1"), collectedUtc));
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
            Assert.True(await queue.EnqueueAsync(CreateValidInfo($"node-{i}"), DateTime.UtcNow));
        }

        Assert.True(await queue.EnqueueAsync(CreateValidInfo("newest"), DateTime.UtcNow));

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

            Assert.True(await firstQueue.EnqueueAsync(CreateValidInfo("node-1"), collectedUtc));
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
            Assert.Equal(2, thirdResult.PendingCount);

            Assert.Equal(2, await store.DeleteAsync([first.PersistenceId], CancellationToken.None));
            var fourthResult = await store.EnqueueAsync(fourth, 2, CancellationToken.None);
            Assert.Equal(1, fourthResult.DroppedCount);
            Assert.Equal(2, fourthResult.PendingCount);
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

    [Fact]
    public async Task SqliteStore_MigratesExistingQueueMetadataWithoutLosingPendingRows()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"opseye-snapshot-queue-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var databasePath = Path.Combine(directory, "queue.db");
            var pendingItem = CreateItem("legacy-pending");
            await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Pooling = false
            }.ToString()))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = """
                    CREATE TABLE MonitoringSnapshotQueue (
                        Sequence INTEGER PRIMARY KEY AUTOINCREMENT,
                        PersistenceId TEXT NOT NULL UNIQUE,
                        Payload TEXT NOT NULL,
                        IsClaimed INTEGER NOT NULL DEFAULT 0
                    );
                    CREATE TABLE MonitoringSnapshotQueueMetadata (
                        Id INTEGER PRIMARY KEY CHECK (Id = 1),
                        DroppedCount INTEGER NOT NULL
                    );
                    INSERT INTO MonitoringSnapshotQueue (PersistenceId, Payload, IsClaimed) VALUES ($id, $payload, 1);
                    INSERT INTO MonitoringSnapshotQueueMetadata (Id, DroppedCount) VALUES (1, 7);
                    """;
                command.Parameters.AddWithValue("$id", pendingItem.PersistenceId.ToString("D"));
                command.Parameters.AddWithValue("$payload", System.Text.Json.JsonSerializer.Serialize(pendingItem));
                await command.ExecuteNonQueryAsync();
            }

            var store = new SqliteMonitoringSnapshotQueueStore(databasePath);
            var state = await store.InitializeAsync(CancellationToken.None);

            Assert.Equal(1, state.PendingCount);
            Assert.Equal(7, state.DroppedCount);
            Assert.Equal(pendingItem.PersistenceId,
                Assert.Single(await store.ReadBatchAsync(10, CancellationToken.None)).PersistenceId);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task SqliteStore_NullPayloadDoesNotLeaveAnUnrecoverableClaimedRow()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"opseye-snapshot-queue-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var databasePath = Path.Combine(directory, "queue.db");
            var store = new SqliteMonitoringSnapshotQueueStore(databasePath);
            await store.InitializeAsync(CancellationToken.None);
            var item = CreateItem("recoverable");
            await store.EnqueueAsync(item, 10, CancellationToken.None);
            var invalidInfo = new MonitoringInfo { Hostname = item.Info.Hostname };
            invalidInfo.Dynamic.CpuInfo = null!;
            var invalidMetricInfo = CreateValidInfo(item.Info.Hostname);
            invalidMetricInfo.Dynamic.CpuInfo.Processor = 0;
            var invalidPayloads = new[]
            {
                "null",
                System.Text.Json.JsonSerializer.Serialize(new MonitoringSnapshotQueueItem(null!, item.CollectedUtc, item.PersistenceId)),
                System.Text.Json.JsonSerializer.Serialize(item with { Info = invalidInfo }),
                System.Text.Json.JsonSerializer.Serialize(item with { Info = invalidMetricInfo }),
                System.Text.Json.JsonSerializer.Serialize(item with { PersistenceId = Guid.NewGuid() })
            };

            foreach (var payload in invalidPayloads)
            {
                await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = databasePath,
                    Pooling = false
                }.ToString()))
                {
                    await connection.OpenAsync();
                    await using var corrupt = connection.CreateCommand();
                    corrupt.CommandText = "UPDATE MonitoringSnapshotQueue SET Payload = $payload WHERE PersistenceId = $id;";
                    corrupt.Parameters.AddWithValue("$id", item.PersistenceId.ToString("D"));
                    corrupt.Parameters.AddWithValue("$payload", payload);
                    await corrupt.ExecuteNonQueryAsync();
                }

                var exception = await Record.ExceptionAsync(() => store.ReadBatchAsync(10, CancellationToken.None));
                Assert.IsType<System.Text.Json.JsonException>(exception);

                await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = databasePath,
                    Pooling = false
                }.ToString()))
                {
                    await connection.OpenAsync();
                    await using var verify = connection.CreateCommand();
                    verify.CommandText = "SELECT IsClaimed FROM MonitoringSnapshotQueue WHERE PersistenceId = $id;";
                    verify.Parameters.AddWithValue("$id", item.PersistenceId.ToString("D"));
                    Assert.Equal(0L, (long)(await verify.ExecuteScalarAsync())!);

                    await using var pending = connection.CreateCommand();
                    pending.CommandText = "SELECT PendingCount FROM MonitoringSnapshotQueueMetadata WHERE Id = 1;";
                    Assert.Equal(1L, (long)(await pending.ExecuteScalarAsync())!);
                }
            }

            await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Pooling = false
            }.ToString()))
            {
                await connection.OpenAsync();
                await using var repair = connection.CreateCommand();
                repair.CommandText = "UPDATE MonitoringSnapshotQueue SET Payload = $payload WHERE PersistenceId = $id;";
                repair.Parameters.AddWithValue("$id", item.PersistenceId.ToString("D"));
                repair.Parameters.AddWithValue("$payload", System.Text.Json.JsonSerializer.Serialize(item));
                await repair.ExecuteNonQueryAsync();
            }

            Assert.Equal(item.PersistenceId, Assert.Single(await store.ReadBatchAsync(10, CancellationToken.None)).PersistenceId);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    private static MonitoringInfo CreateValidInfo(string hostname) => new()
    {
        Hostname = hostname,
        Dynamic = new DynamicInfo { CpuInfo = new CpuInfo { Processor = 1 } }
    };

    private static MonitoringSnapshotQueueItem CreateItem(string hostname) => new(
        CreateValidInfo(hostname),
        DateTime.UtcNow,
        Guid.NewGuid());
}
