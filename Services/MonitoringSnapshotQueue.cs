using System.Threading.Channels;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed class MonitoringSnapshotQueue
{
    private const int Capacity = 5_000;

    private readonly Channel<MonitoringInfo> _channel = Channel.CreateBounded<MonitoringInfo>(
        new BoundedChannelOptions(Capacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });

    public bool Enqueue(MonitoringInfo info) => _channel.Writer.TryWrite(info);

    public ChannelReader<MonitoringInfo> Reader => _channel.Reader;
}
