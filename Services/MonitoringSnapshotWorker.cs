using Microsoft.EntityFrameworkCore;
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

            try
            {
                await using var db = await dbFactory.CreateDbContextAsync(stoppingToken);
                db.HostSnapshots.AddRange(batch.Select(ToEntity));
                await db.SaveChangesAsync(stoppingToken);
                healthState.MarkSuccess("snapshot-persistence");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                queue.RecordPersistenceFailure(batch.Count);
                logger.LogWarning(
                    "Failed to persist a batch of {SnapshotCount} monitoring snapshots ({ErrorType}).",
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
            CreatedUtc = item.CollectedUtc
        };
    }
}
