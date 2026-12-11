using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class LogAnalysisPayloadBuilderTests
{
    [Fact]
    public void Build_ExcludesStaticAndConfiguredIpRowsFromApplicationMetrics()
    {
        var builder = new LogAnalysisPayloadBuilder(new LogAnalysisRuntimeSettings
        {
            ExcludedIpPatterns = ["10.0.0.5"]
        });
        var rows = new List<ParsedLogRow>
        {
            new() { Ip = "10.0.0.5", Uri = "/assets/app.css", Referrer = "-", Status = "200" },
            new() { Ip = "10.0.0.5", Uri = "/admin", Referrer = "-", Status = "404" },
            new() { Ip = " 192.0.2.1 ", Uri = "/home", Referrer = "-", Status = "200" },
            new() { Ip = "192.0.2.1", Uri = "/home", Referrer = string.Empty, Status = "200" },
            new() { Ip = string.Empty, Uri = "/health", Referrer = "https://example.test/", Status = "200" }
        };

        var result = builder.Build(rows, CancellationToken.None);

        Assert.Equal(5, result.TotalRequestCount);
        Assert.Equal(3, result.AnalyzedRequestCount);
        Assert.Equal(1, result.ExcludedRequestCount);
        Assert.Equal(1, result.ExcludedStaticAssetRequestCount);
        Assert.Equal(1, result.UniqueIpCount);
        Assert.Equal(2d / 3d, result.RefererMissingRatio, precision: 10);
    }
}
