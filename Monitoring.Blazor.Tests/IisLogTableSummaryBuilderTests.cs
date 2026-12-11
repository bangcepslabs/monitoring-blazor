using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class IisLogTableSummaryBuilderTests
{
    [Fact]
    public void Build_CreatesStatusUrlAndUniqueSummariesWhileFilteringTopIpCandidates()
    {
        var builder = new IisLogTableSummaryBuilder(new LogAnalysisRuntimeSettings());
        var rows = new List<ParsedLogRow>
        {
            new() { Ip = " 203.0.113.8 ", Uri = "/home", Status = "200" },
            new() { Ip = "203.0.113.8", Uri = "/home", Status = "404" },
            new() { Ip = "203.0.113.9", Uri = "/api", Status = string.Empty },
            new() { Ip = "121.131.195.9", Uri = "/private", Status = "500" },
            new() { Ip = "198.51.100.3", Uri = "/site.css", Status = "200" }
        };

        var summary = builder.Build(rows);

        Assert.Equal(new KeyValuePair<string, long>("200", 2), summary.StatusSummary[0]);
        Assert.Equal(new KeyValuePair<string, long>("404", 1), summary.StatusSummary[1]);
        Assert.Equal(new KeyValuePair<string, long>("500", 1), summary.StatusSummary[2]);
        Assert.Equal(new KeyValuePair<string, long>("/home", 2), summary.TopUrls[0]);
        Assert.Equal(new LogCountItem("203.0.113.8", 2), summary.TopIpAccess[0]);
        Assert.DoesNotContain(summary.TopIpAccess, item => item.Value is "121.131.195.9" or "198.51.100.3");
        Assert.Equal(5, summary.UniqueIpCount);
        Assert.Equal(4, summary.UniqueUrlCount);
    }

    [Fact]
    public void Build_AppliesConfiguredExcludedIpPatternsToTopIpSummary()
    {
        var builder = new IisLogTableSummaryBuilder(new LogAnalysisRuntimeSettings
        {
            ExcludedIpPatterns = ["198.51.100.*"]
        });

        var summary = builder.Build([
            new ParsedLogRow { Ip = "198.51.100.8", Uri = "/login", Status = "200" },
            new ParsedLogRow { Ip = "203.0.113.8", Uri = "/login", Status = "200" }
        ]);

        Assert.Equal([new LogCountItem("203.0.113.8", 1)], summary.TopIpAccess);
    }
}
