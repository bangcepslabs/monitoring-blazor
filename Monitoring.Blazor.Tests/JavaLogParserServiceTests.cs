using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class JavaLogParserServiceTests
{
    [Fact]
    public async Task ParseAsync_ReadsLinesIncrementallyAndJoinsStackTraceContinuations()
    {
        var parser = new JavaLogParserService();
        using var reader = new StringReader(
            "2026-11-16 10:11:12 INFO [main] com.example.App - Startup failed\r\n" +
            "    at com.example.App.run(App.java:42)\r\n" +
            "Caused by: java.lang.IllegalStateException\r\n" +
            "2026-11-16 10:11:13 WARN [main] com.example.App - retrying\r\n");

        var entries = await parser.ParseAsync(reader, "application.log");

        Assert.Equal(2, entries.Count);
        Assert.Equal(
            "Startup failed" + Environment.NewLine +
            "at com.example.App.run(App.java:42)" + Environment.NewLine +
            "Caused by: java.lang.IllegalStateException",
            entries[0].Message);
        Assert.Equal("application.log", entries[0].SourceFile);
        Assert.Equal("retrying", entries[1].Message);
    }

    [Fact]
    public async Task ParseAsync_PropagatesCancellationWhileReading()
    {
        var parser = new JavaLogParserService();
        using var reader = new StringReader("2026-11-16 10:11:12 INFO [main] com.example.App - Startup");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            parser.ParseAsync(reader, "application.log", cancellationToken: cancellation.Token));
    }
}
