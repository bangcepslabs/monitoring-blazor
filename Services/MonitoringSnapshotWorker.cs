using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed class MonitoringSnapshotWorker(
    MonitoringSnapshotQueue queue,
    IDbContextFactory<MonitoringDbContext> dbFactory,
    ILogger<MonitoringSnapshotWorker> logger,
    MonitoringHealthState healthState,
    DatabaseInitializationHealthState databaseInitializationHealth) : BackgroundService
{
    private const int MaxBatchSize = 100;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await databaseInitializationHealth.WaitUntilReadyAsync(stoppingToken);
        while (await queue.Reader.WaitToReadAsync(stoppingToken))
        {
            var batch = new List<MonitoringSnapshotQueueItem>(MaxBatchSize);
            while (batch.Count < MaxBatchSize && queue.Reader.TryRead(out var info))
            {
                batch.Add(info);
            }

            if (batch.Count == 0)
            {
                continue;
            }

            var persistenceIds = batch.Select(item => item.PersistenceId).ToArray();
            try
            {
                await using var db = await dbFactory.CreateDbContextAsync(stoppingToken);
                var entities = batch.Select(ToEntity).ToArray();
                var strategy = db.Database.IsSqlServer()
                    ? new SqlServerRetryingExecutionStrategy(db, 3, TimeSpan.FromSeconds(5), [258])
                    : db.Database.CreateExecutionStrategy();

                await strategy.ExecuteInTransactionAsync(
                    db,
                    operation: async (context, token) =>
                    {
                        context.HostSnapshots.AddRange(entities);
                        return await context.SaveChangesAsync(acceptAllChangesOnSuccess: false, cancellationToken: token);
                    },
                    verifySucceeded: async (context, token) =>
                    {
                        var persistedCount = await context.HostSnapshots
                            .AsNoTracking()
                            .CountAsync(snapshot => snapshot.PersistenceId.HasValue && persistenceIds.Contains(snapshot.PersistenceId.Value), token);
                        return persistedCount == persistenceIds.Length;
                    },
                    cancellationToken: stoppingToken);
                db.ChangeTracker.AcceptAllChanges();
                healthState.MarkSuccess("snapshot-persistence");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                var failedCount = batch.Count;
                try
                {
                    var persistedCount = await CountPersistedSnapshotsAsync(persistenceIds, stoppingToken);
                    if (persistedCount == batch.Count)
                    {
                        healthState.MarkSuccess("snapshot-persistence");
                        continue;
                    }

                    failedCount = Math.Max(0, batch.Count - persistedCount);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception verificationException)
                {
                    logger.LogWarning(
                        "Could not verify a monitoring snapshot batch after a persistence error ({ErrorType}).",
                        verificationException.GetType().Name);
                }

                if (failedCount == 0)
                {
                    healthState.MarkSuccess("snapshot-persistence");
                    continue;
                }

                queue.RecordPersistenceFailure(failedCount);
                logger.LogWarning(
                    "Failed to persist {FailedSnapshotCount} of {SnapshotCount} monitoring snapshots ({ErrorType}).",
                    failedCount,
                    batch.Count,
                    ex.GetType().Name);
                healthState.MarkFailure("snapshot-persistence", ex);
            }
        }
    }

    private static HostSnapshotEntity ToEntity(MonitoringSnapshotQueueItem item)
    {
        var info = item.Info;
        return new HostSnapshotEntity
        {
            Hostname = info.Hostname,
            Ip = info.Ip,
            Os = info.Os,
            TargetUrl = info.TargetUrl,
            Status = info.Status,
            CpuUsage = info.Dynamic.CpuInfo.Usage,
            MemoryUsage = info.Dynamic.MemoryInfo.Usage,
            DiskUsage = info.Dynamic.DiskInfo.Percent,
            SentMbps = info.Dynamic.NetworkInfo.SentMbps,
            RecvMbps = info.Dynamic.NetworkInfo.RecvMbps,
            BytesSent = unchecked((long)info.Dynamic.NetworkInfo.BytesSent),
            BytesRecv = unchecked((long)info.Dynamic.NetworkInfo.BytesRecv),
            PersistenceId = item.PersistenceId,
            CreatedUtc = item.CollectedUtc
        };
    }

    private async Task<int> CountPersistedSnapshotsAsync(Guid[] persistenceIds, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.HostSnapshots
            .AsNoTracking()
            .CountAsync(snapshot => snapshot.PersistenceId.HasValue && persistenceIds.Contains(snapshot.PersistenceId.Value), cancellationToken);
    }
}
