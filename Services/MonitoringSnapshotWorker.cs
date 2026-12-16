using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed class MonitoringSnapshotWorker : BackgroundService
{
    private const int MaxBatchSize = 100;
    private readonly MonitoringSnapshotQueue _queue;
    private readonly IDbContextFactory<MonitoringDbContext> _dbFactory;
    private readonly ILogger<MonitoringSnapshotWorker> _logger;
    private readonly MonitoringHealthState _healthState;
    private readonly DatabaseInitializationHealthState _databaseInitializationHealth;
    private readonly TimeSpan _retryDelay;

    public MonitoringSnapshotWorker(
        MonitoringSnapshotQueue queue,
        IDbContextFactory<MonitoringDbContext> dbFactory,
        ILogger<MonitoringSnapshotWorker> logger,
        MonitoringHealthState healthState,
        DatabaseInitializationHealthState databaseInitializationHealth)
        : this(queue, dbFactory, logger, healthState, databaseInitializationHealth, TimeSpan.FromSeconds(5))
    {
    }

    internal MonitoringSnapshotWorker(
        MonitoringSnapshotQueue queue,
        IDbContextFactory<MonitoringDbContext> dbFactory,
        ILogger<MonitoringSnapshotWorker> logger,
        MonitoringHealthState healthState,
        DatabaseInitializationHealthState databaseInitializationHealth,
        TimeSpan retryDelay)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(retryDelay, TimeSpan.Zero);
        _queue = queue;
        _dbFactory = dbFactory;
        _logger = logger;
        _healthState = healthState;
        _databaseInitializationHealth = databaseInitializationHealth;
        _retryDelay = retryDelay;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await _databaseInitializationHealth.WaitUntilReadyAsync(stoppingToken);
        while (await _queue.Reader.WaitToReadAsync(stoppingToken))
        {
            var batch = new List<MonitoringSnapshotQueueItem>(MaxBatchSize);
            while (batch.Count < MaxBatchSize && _queue.Reader.TryRead(out var info))
            {
                batch.Add(info);
            }

            if (batch.Count == 0)
            {
                continue;
            }

            await PersistBatchWithRetryAsync(batch, stoppingToken);
        }
    }

    private async Task PersistBatchWithRetryAsync(List<MonitoringSnapshotQueueItem> batch, CancellationToken stoppingToken)
    {
        var consecutiveFailures = 0;
        while (batch.Count > 0)
        {
            var persistenceIds = batch.Select(item => item.PersistenceId).ToArray();
            try
            {
                await using var db = await _dbFactory.CreateDbContextAsync(stoppingToken);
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
                _healthState.MarkSuccess("snapshot-persistence");
                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                _queue.RecordPersistenceFailure(batch.Count);
                throw;
            }
            catch (Exception exception)
            {
                try
                {
                    var persistedIds = await GetPersistedSnapshotIdsAsync(persistenceIds, stoppingToken);
                    if (persistedIds.Count > 0)
                    {
                        batch.RemoveAll(item => persistedIds.Contains(item.PersistenceId));
                    }

                    if (batch.Count == 0)
                    {
                        _healthState.MarkSuccess("snapshot-persistence");
                        return;
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    _queue.RecordPersistenceFailure(batch.Count);
                    throw;
                }
                catch (Exception verificationException)
                {
                    _logger.LogWarning(
                        "Could not verify a monitoring snapshot batch after a persistence error ({ErrorType}).",
                        verificationException.GetType().Name);
                }

                var retryDelay = WorkerRetryDelayPolicy.ForFailure(++consecutiveFailures, _retryDelay);
                _logger.LogWarning(
                    "Failed to persist {FailedSnapshotCount} monitoring snapshots ({ErrorType}); retrying in {RetryDelaySeconds} seconds.",
                    batch.Count,
                    exception.GetType().Name,
                    retryDelay.TotalSeconds);
                _healthState.MarkFailure("snapshot-persistence", exception);
                try
                {
                    await Task.Delay(retryDelay, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    _queue.RecordPersistenceFailure(batch.Count);
                    throw;
                }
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

    private async Task<HashSet<Guid>> GetPersistedSnapshotIdsAsync(Guid[] persistenceIds, CancellationToken cancellationToken)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var persistedIds = await db.HostSnapshots
            .AsNoTracking()
            .Where(snapshot => snapshot.PersistenceId.HasValue && persistenceIds.Contains(snapshot.PersistenceId.Value))
            .Select(snapshot => snapshot.PersistenceId!.Value)
            .ToListAsync(cancellationToken);
        return persistedIds.ToHashSet();
    }
}
