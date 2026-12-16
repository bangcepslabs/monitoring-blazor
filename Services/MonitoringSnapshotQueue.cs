using System.Threading.Channels;
using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed record MonitoringSnapshotQueueItem(MonitoringInfo Info, DateTime CollectedUtc, Guid PersistenceId);

public sealed class MonitoringSnapshotQueue
{
    public const int BufferCapacity = 10_000;

    private readonly IMonitoringSnapshotQueueStore _store;
    private readonly ILogger<MonitoringSnapshotQueue> _logger;
    private readonly Channel<bool> _available = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true,
            SingleWriter = false
        });
    private readonly SemaphoreSlim _initializationGate = new(1, 1);
    private readonly SemaphoreSlim _mutationGate = new(1, 1);
    private bool _initialized;
    private int _pendingCount;
    private int _storageFailure;
    private long _droppedCount;
    private long _persistenceFailureCount;

    public MonitoringSnapshotQueue(IConfiguration configuration, ILogger<MonitoringSnapshotQueue> logger)
        : this(CreateStore(configuration), logger)
    {
    }

    internal MonitoringSnapshotQueue(IMonitoringSnapshotQueueStore store)
        : this(store, NullLogger<MonitoringSnapshotQueue>.Instance)
    {
    }

    private MonitoringSnapshotQueue(IMonitoringSnapshotQueueStore store, ILogger<MonitoringSnapshotQueue> logger)
    {
        _store = store;
        _logger = logger;
    }

    public async Task<bool> EnqueueAsync(MonitoringInfo info, DateTime collectedUtc, CancellationToken cancellationToken = default)
    {
        var mutationGateHeld = false;
        try
        {
            await EnsureInitializedAsync(cancellationToken);
            await _mutationGate.WaitAsync(cancellationToken);
            mutationGateHeld = true;
            var item = new MonitoringSnapshotQueueItem(info, collectedUtc, Guid.NewGuid());
            var result = await _store.EnqueueAsync(item, BufferCapacity, cancellationToken);
            Interlocked.Exchange(ref _pendingCount, result.PendingCount);
            Interlocked.Add(ref _droppedCount, result.DroppedCount);
            Interlocked.Exchange(ref _storageFailure, 0);
            _available.Writer.TryWrite(true);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            Interlocked.Increment(ref _persistenceFailureCount);
            Interlocked.Exchange(ref _storageFailure, 1);
            _logger.LogWarning("Could not queue a monitoring snapshot ({ErrorType}).", exception.GetType().Name);
            return false;
        }
        finally
        {
            if (mutationGateHeld)
            {
                _mutationGate.Release();
            }
        }
    }

    public async Task<IReadOnlyList<MonitoringSnapshotQueueItem>> ReadBatchAsync(int maxCount, CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken);
        await _mutationGate.WaitAsync(cancellationToken);
        try
        {
            var batch = await _store.ReadBatchAsync(maxCount, cancellationToken);
            if (batch.Count > 0)
            {
                Interlocked.Add(ref _pendingCount, -batch.Count);
            }

            return batch;
        }
        finally
        {
            _mutationGate.Release();
        }
    }

    public async Task AcknowledgeAsync(IReadOnlyCollection<Guid> persistenceIds, CancellationToken cancellationToken)
    {
        if (persistenceIds.Count == 0)
        {
            return;
        }

        await EnsureInitializedAsync(cancellationToken);
        await _mutationGate.WaitAsync(cancellationToken);
        try
        {
            Interlocked.Exchange(ref _pendingCount, await _store.DeleteAsync(persistenceIds, cancellationToken));
        }
        finally
        {
            _mutationGate.Release();
        }
    }

    public async Task WaitForDataAsync(CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken);
        while (PendingCount == 0)
        {
            await _available.Reader.ReadAsync(cancellationToken);
        }
    }

    public int PendingCount => Volatile.Read(ref _pendingCount);

    public long DroppedCount => Interlocked.Read(ref _droppedCount);

    public long PersistenceFailureCount => Interlocked.Read(ref _persistenceFailureCount);

    public bool IsReady => Volatile.Read(ref _storageFailure) == 0;

    public void RecordPersistenceFailure(int snapshotCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(snapshotCount);
        Interlocked.Add(ref _persistenceFailureCount, snapshotCount);
    }

    private async Task EnsureInitializedAsync(CancellationToken cancellationToken)
    {
        if (_initialized)
        {
            return;
        }

        await _initializationGate.WaitAsync(cancellationToken);
        try
        {
            if (_initialized)
            {
                return;
            }

            var state = await _store.InitializeAsync(cancellationToken);
            _pendingCount = state.PendingCount;
            _droppedCount = state.DroppedCount;
            _initialized = true;
            if (_pendingCount > 0)
            {
                _available.Writer.TryWrite(true);
            }
        }
        finally
        {
            _initializationGate.Release();
        }
    }

    private static IMonitoringSnapshotQueueStore CreateStore(IConfiguration configuration)
    {
        var configuredDirectory = configuration.GetValue<string>("Monitoring:DataDirectory");
        var dataDirectory = string.IsNullOrWhiteSpace(configuredDirectory)
            ? AppContext.BaseDirectory
            : Path.GetFullPath(configuredDirectory);
        Directory.CreateDirectory(dataDirectory);
        var path = Path.Combine(dataDirectory, "monitoring-snapshot-queue.db");
        return new SqliteMonitoringSnapshotQueueStore(path);
    }
}

internal sealed record MonitoringSnapshotQueueState(int PendingCount, long DroppedCount);

internal sealed record MonitoringSnapshotQueueEnqueueResult(int PendingCount, long DroppedCount);

internal interface IMonitoringSnapshotQueueStore
{
    Task<MonitoringSnapshotQueueState> InitializeAsync(CancellationToken cancellationToken);

    Task<MonitoringSnapshotQueueEnqueueResult> EnqueueAsync(
        MonitoringSnapshotQueueItem item,
        int capacity,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<MonitoringSnapshotQueueItem>> ReadBatchAsync(int maxCount, CancellationToken cancellationToken);

    Task<int> DeleteAsync(IReadOnlyCollection<Guid> persistenceIds, CancellationToken cancellationToken);
}
