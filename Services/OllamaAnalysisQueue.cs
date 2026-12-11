using System.Threading.Channels;

namespace Monitoring.Blazor.Services;

public sealed class OllamaAnalysisQueue
{
    public const int DefaultCapacity = 10;

    private readonly Channel<OllamaAnalyzeRequest> _channel;

    public OllamaAnalysisQueue(int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _channel = Channel.CreateBounded<OllamaAnalyzeRequest>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });
    }

    public bool TryEnqueue(OllamaAnalyzeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _channel.Writer.TryWrite(request);
    }

    public ValueTask<OllamaAnalyzeRequest> ReadAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAsync(cancellationToken);
}

public sealed record OllamaAnalyzeRequest(
    string Prompt,
    string? SystemPrompt,
    string? Source,
    DateOnly? LogDate,
    long? TotalRows,
    long? Status5xxCount,
    double? Status5xxRatio,
    string? UserQuestion);
