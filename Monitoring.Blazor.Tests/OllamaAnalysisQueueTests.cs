using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class OllamaAnalysisQueueTests
{
    [Fact]
    public async Task TryEnqueue_RejectsRequestsAfterCapacityIsReached()
    {
        var queue = new OllamaAnalysisQueue(capacity: 2);

        Assert.True(queue.TryEnqueue(new("first", null, "manual", null, 0, 0, 0, null)));
        Assert.True(queue.TryEnqueue(new("second", null, "manual", null, 0, 0, 0, null)));
        Assert.False(queue.TryEnqueue(new("third", null, "manual", null, 0, 0, 0, null)));

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var first = await queue.ReadAsync(cancellation.Token);
        var second = await queue.ReadAsync(cancellation.Token);
        Assert.Equal("first", first.Prompt);
        Assert.Equal("second", second.Prompt);
    }
}
