using System.Threading.Channels;

namespace Monitoring.Blazor.Services;

public sealed class AlertDispatcher
{
    public const int Capacity = 1_000;

    private readonly Channel<AlertMessage> _channel;
    private readonly ILogger<AlertDispatcher> _logger;
    private long _droppedCount;

    public AlertDispatcher(ILogger<AlertDispatcher> logger)
    {
        _logger = logger;
        _channel = Channel.CreateBounded<AlertMessage>(new BoundedChannelOptions(Capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
            AllowSynchronousContinuations = false
        });
    }

    public bool Enqueue(AlertMessage message)
    {
        if (_channel.Writer.TryWrite(message))
        {
            return true;
        }

        var droppedCount = Interlocked.Increment(ref _droppedCount);
        if (droppedCount == 1 || droppedCount % 100 == 0)
        {
            _logger.LogWarning(
                "Alert queue is full. Dropped {DroppedCount} alerts so far; queue capacity is {Capacity}.",
                droppedCount,
                Capacity);
        }

        return false;
    }

    public long DroppedCount => Interlocked.Read(ref _droppedCount);

    public int QueuedCount => _channel.Reader.Count;

    public ChannelReader<AlertMessage> Reader => _channel.Reader;
}
