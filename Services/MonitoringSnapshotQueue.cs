using System.Threading.Channels;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed record MonitoringSnapshotQueueItem(MonitoringInfo Info, DateTime CollectedUtc, Guid PersistenceId);

public sealed class MonitoringSnapshotQueue
{
    public const int BufferCapacity = 10_000;

    private long _droppedCount;
    private long _persistenceFailureCount;

    private readonly Channel<MonitoringSnapshotQueueItem> _channel;

    public MonitoringSnapshotQueue()
    {
        _channel = Channel.CreateBounded<MonitoringSnapshotQueueItem>(
            new BoundedChannelOptions(BufferCapacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false
            },
            _ => Interlocked.Increment(ref _droppedCount));
    }

    public bool Enqueue(MonitoringInfo info, DateTime collectedUtc) =>
        _channel.Writer.TryWrite(new MonitoringSnapshotQueueItem(info, collectedUtc, Guid.NewGuid()));

    public ChannelReader<MonitoringSnapshotQueueItem> Reader => _channel.Reader;

    public int PendingCount => _channel.Reader.Count;

    public long DroppedCount => Interlocked.Read(ref _droppedCount);

    public long PersistenceFailureCount => Interlocked.Read(ref _persistenceFailureCount);

    public void RecordPersistenceFailure(int snapshotCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(snapshotCount);
        Interlocked.Add(ref _persistenceFailureCount, snapshotCount);
    }
}
