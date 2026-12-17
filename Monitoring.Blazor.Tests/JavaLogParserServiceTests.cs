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

    [Fact]
    public void ParseLines_RecognizesSpringAndTomcatFormats()
    {
        var parser = new JavaLogParserService();
        var entries = parser.ParseLines(
        [
            "2026-11-16T10:11:12.123 INFO 12345 --- [main] com.example.App : startup",
            "Nov 16, 2026 10:11:13 AM org.apache.catalina WARN: retrying"
        ],
        "application.log");

        Assert.Collection(entries,
            spring =>
            {
                Assert.Equal("com.example.App", spring.Logger);
                Assert.Equal("INFO", spring.Level);
                Assert.Equal("startup", spring.Message);
            },
            tomcat =>
            {
                Assert.Equal("org.apache.catalina", tomcat.Logger);
                Assert.Equal("WARN", tomcat.Level);
                Assert.Equal("retrying", tomcat.Message);
            });
    }

    [Fact]
    public void ParseLines_HandlesLongMalformedThreadWithoutUnboundedRegexMatching()
    {
        var parser = new JavaLogParserService();
        var malformedLine = "2026-11-16 10:11:12 INFO 12345 --- [" + new string('x', 128_000);

        Assert.Empty(parser.ParseLines([malformedLine], "application.log"));
    }
}
