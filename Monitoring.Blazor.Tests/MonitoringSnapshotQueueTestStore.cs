using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Tests;

internal sealed class InMemoryMonitoringSnapshotQueueStore : IMonitoringSnapshotQueueStore
{
    private readonly object _gate = new();
    private readonly List<MonitoringSnapshotQueueItem> _items = [];
    private long _droppedCount;

    public Task<MonitoringSnapshotQueueState> InitializeAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult(new MonitoringSnapshotQueueState(_items.Count, _droppedCount));
        }
    }

    public Task<MonitoringSnapshotQueueEnqueueResult> EnqueueAsync(
        MonitoringSnapshotQueueItem item,
        int capacity,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            _items.Add(item);
            var dropped = Math.Max(0, _items.Count - capacity);
            if (dropped > 0)
            {
                _items.RemoveRange(0, dropped);
                _droppedCount += dropped;
            }

            return Task.FromResult(new MonitoringSnapshotQueueEnqueueResult(_items.Count, dropped));
        }
    }

    public Task<IReadOnlyList<MonitoringSnapshotQueueItem>> ReadBatchAsync(int maxCount, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<MonitoringSnapshotQueueItem>>(_items.Take(maxCount).ToArray());
        }
    }

    public Task<int> DeleteAsync(IReadOnlyCollection<Guid> persistenceIds, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            _items.RemoveAll(item => persistenceIds.Contains(item.PersistenceId));
            return Task.FromResult(_items.Count);
        }
    }
}

internal sealed class FailingMonitoringSnapshotQueueStore : IMonitoringSnapshotQueueStore
{
    public bool ShouldFailWrites { get; set; } = true;

    public Task<MonitoringSnapshotQueueState> InitializeAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new MonitoringSnapshotQueueState(0, 0));

    public Task<MonitoringSnapshotQueueEnqueueResult> EnqueueAsync(
        MonitoringSnapshotQueueItem item,
        int capacity,
        CancellationToken cancellationToken) =>
        ShouldFailWrites
            ? Task.FromException<MonitoringSnapshotQueueEnqueueResult>(new IOException("spool unavailable"))
            : Task.FromResult(new MonitoringSnapshotQueueEnqueueResult(1, 0));

    public Task<IReadOnlyList<MonitoringSnapshotQueueItem>> ReadBatchAsync(int maxCount, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<MonitoringSnapshotQueueItem>>([]);

    public Task<int> DeleteAsync(IReadOnlyCollection<Guid> persistenceIds, CancellationToken cancellationToken) =>
        Task.FromResult(0);
}

internal static class MonitoringSnapshotQueueTestFactory
{
    public static MonitoringSnapshotQueue Create() => new(new InMemoryMonitoringSnapshotQueueStore());

    public static MonitoringSnapshotQueue CreateFailing() => new(new FailingMonitoringSnapshotQueueStore());

    public static MonitoringSnapshotQueue CreateRecoverable(out FailingMonitoringSnapshotQueueStore store)
    {
        store = new FailingMonitoringSnapshotQueueStore();
        return new MonitoringSnapshotQueue(store);
    }
}
