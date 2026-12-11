using System.Threading.Channels;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed class MonitoringSnapshotQueue
{
    public const int BufferCapacity = 5_000;

    private long _droppedCount;

    private readonly Channel<MonitoringInfo> _channel;

    public MonitoringSnapshotQueue()
    {
        _channel = Channel.CreateBounded<MonitoringInfo>(
            new BoundedChannelOptions(BufferCapacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false
            },
            _ => Interlocked.Increment(ref _droppedCount));
    }

    public bool Enqueue(MonitoringInfo info) => _channel.Writer.TryWrite(info);

    public ChannelReader<MonitoringInfo> Reader => _channel.Reader;

    public int PendingCount => _channel.Reader.Count;

    public long DroppedCount => Interlocked.Read(ref _droppedCount);
}
