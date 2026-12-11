using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class IisLogWorkspaceSummaryBuilderTests
{
    [Fact]
    public void Build_SortsCountsAndAppliesBoundedTopLists()
    {
        var data = new IisLogWorkspaceSummaryData(
            TotalRows: 42,
            UniqueIps: 12,
            UniqueUrls: 23,
            ApplicationRequestCount: 30,
            ApplicationUniqueIps: 11,
            ApplicationUniqueUrls: 20,
            StaticAssetRequests: 12,
            StatusCounts: [new("500", 5), new("200", 8), new("404", 5)],
            ApplicationStatusCounts: [new("500", 2), new("200", 7)],
            ApplicationUrlCounts: Enumerable.Range(0, 10).Select(index => new KeyValuePair<string, long>($"/path-{index:D2}", 3)).ToArray(),
            ApplicationIpCounts: Enumerable.Range(0, 7).Select(index => new KeyValuePair<string, long>($"192.0.2.{index}", 4)).ToArray());

        var summary = IisLogWorkspaceSummaryBuilder.Build(data);

        Assert.Equal(42, summary.TotalRows);
        Assert.Equal(12, summary.UniqueIps);
        Assert.Equal(23, summary.UniqueUrls);
        Assert.Equal(["200", "404", "500"], summary.StatusCounts.Select(item => item.Key));
        Assert.Equal(["200", "500"], summary.ApplicationStatusCounts.Select(item => item.Key));
        Assert.Equal(8, summary.TopUrls.Count);
        Assert.Equal("/path-00", summary.TopUrls[0].Key);
        Assert.Equal(5, summary.TopIps.Count);
        Assert.Equal("192.0.2.0", summary.TopIps[0].Key);
        Assert.Equal(30, summary.ApplicationRequestCount);
        Assert.Equal(11, summary.ApplicationUniqueIps);
        Assert.Equal(20, summary.ApplicationUniqueUrls);
        Assert.Equal(12, summary.StaticAssetRequests);
    }
}
