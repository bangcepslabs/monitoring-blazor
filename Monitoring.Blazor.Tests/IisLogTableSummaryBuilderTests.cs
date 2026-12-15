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

    [Fact]
    public void Build_EnumeratesInputOnlyOnceForAllTableSummaries()
    {
        var builder = new IisLogTableSummaryBuilder(new LogAnalysisRuntimeSettings());
        var rows = new SinglePassRows(
        [
            new ParsedLogRow { Ip = "203.0.113.8", Uri = "/z", Status = "200" },
            new ParsedLogRow { Ip = "203.0.113.9", Uri = "/a", Status = "404" },
            new ParsedLogRow { Ip = "203.0.113.8", Uri = "/z", Status = "200" },
            new ParsedLogRow { Ip = "203.0.113.9", Uri = "/a", Status = "404" }
        ]);

        var summary = builder.Build(rows);

        Assert.Equal(new KeyValuePair<string, long>("/z", 2), summary.TopUrls[0]);
        Assert.Equal(new KeyValuePair<string, long>("/a", 2), summary.TopUrls[1]);
        Assert.Equal(2, summary.UniqueIpCount);
        Assert.Equal(2, summary.UniqueUrlCount);
    }

    [Fact]
    public void Build_KeepsExistingTopEightAndTopFiveOrderingForManyUniqueValues()
    {
        var builder = new IisLogTableSummaryBuilder(new LogAnalysisRuntimeSettings());
        var rows = Enumerable.Range(0, 20)
            .Select(index => new ParsedLogRow
            {
                Ip = $"198.51.100.{index:D2}",
                Uri = $"/path-{index:D2}",
                Status = "200"
            })
            .ToList();

        var summary = builder.Build(rows);

        Assert.Equal(
            Enumerable.Range(0, 8).Select(index => new KeyValuePair<string, long>($"/path-{index:D2}", 1)),
            summary.TopUrls);
        Assert.Equal(
            Enumerable.Range(0, 5).Select(index => new LogCountItem($"198.51.100.{index:D2}", 1)),
            summary.TopIpAccess);
        Assert.Equal(20, summary.UniqueUrlCount);
        Assert.Equal(20, summary.UniqueIpCount);
    }

    private sealed class SinglePassRows(IReadOnlyList<ParsedLogRow> rows) : IReadOnlyCollection<ParsedLogRow>
    {
        private int _enumerationCount;
        public int Count => rows.Count;

        public IEnumerator<ParsedLogRow> GetEnumerator()
        {
            if (Interlocked.Increment(ref _enumerationCount) > 1)
            {
                throw new InvalidOperationException("The input was enumerated more than once.");
            }

            return rows.GetEnumerator();
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
