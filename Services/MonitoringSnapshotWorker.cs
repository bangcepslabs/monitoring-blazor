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
        var consecutiveQueueFailures = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            IReadOnlyList<MonitoringSnapshotQueueItem> batch;
            try
            {
                await _queue.WaitForDataAsync(stoppingToken);
                batch = await _queue.ReadBatchAsync(MaxBatchSize, stoppingToken);
                consecutiveQueueFailures = 0;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                var retryDelay = WorkerRetryDelayPolicy.ForFailure(++consecutiveQueueFailures, _retryDelay);
                _logger.LogWarning(
                    "Could not read the durable monitoring snapshot queue ({ErrorType}); retrying in {RetryDelaySeconds} seconds.",
                    exception.GetType().Name,
                    retryDelay.TotalSeconds);
                _healthState.MarkFailure("snapshot-persistence", exception);
                await Task.Delay(retryDelay, stoppingToken);
                continue;
            }

            if (batch.Count == 0)
            {
                continue;
            }

            await PersistBatchWithRetryAsync(batch.ToList(), stoppingToken);
            await AcknowledgeBatchWithRetryAsync(batch, stoppingToken);
        }
    }

    private async Task AcknowledgeBatchWithRetryAsync(
        IReadOnlyList<MonitoringSnapshotQueueItem> batch,
        CancellationToken stoppingToken)
    {
        var consecutiveFailures = 0;
        while (true)
        {
            try
            {
                await _queue.AcknowledgeAsync(batch.Select(item => item.PersistenceId).ToArray(), stoppingToken);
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
                var retryDelay = WorkerRetryDelayPolicy.ForFailure(++consecutiveFailures, _retryDelay);
                _logger.LogWarning(
                    "Could not acknowledge {SnapshotCount} persisted monitoring snapshots ({ErrorType}); retrying in {RetryDelaySeconds} seconds.",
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
