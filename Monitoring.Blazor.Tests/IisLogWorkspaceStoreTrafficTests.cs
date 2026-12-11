using Microsoft.Extensions.Configuration;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class IisLogWorkspaceStoreTrafficTests
{
    [Fact]
    public async Task GetTopTrafficPathsAsync_GroupsQueryVariantsAcrossFullWorkspace()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"iis-path-traffic-{Guid.NewGuid():N}");
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Monitoring:DataDirectory"] = directory })
            .Build();
        var store = new IisLogWorkspaceStore(configuration);
        try
        {
            await using var writer = await store.CreateAsync(0, DateTime.UtcNow, CancellationToken.None, "test-member");
            await writer.AppendAsync(
            [
                new ParsedLogRow { Date = "2026-11-16", Time = "01:00:00", Uri = "/board/inform.aspx?id=1", Ip = "192.0.2.1", Status = "200" },
                new ParsedLogRow { Date = "2026-11-16", Time = "01:00:01", Uri = "/board/inform.aspx?id=2", Ip = "192.0.2.2", Status = "404" },
                new ParsedLogRow { Date = "2026-11-16", Time = "01:00:02", Uri = "/health", Ip = "192.0.2.1", Status = "200" }
            ], CancellationToken.None);
            await writer.CompleteAsync(CancellationToken.None);

            var paths = await store.GetTopTrafficPathsAsync(writer.Id, new IisLogFilterCriteria(), ownerId: "test-member");
            var board = paths[0];
            Assert.Equal("/board/inform.aspx", board.Path);
            Assert.Equal(2, board.Requests);
            Assert.Equal(2, board.UniqueIps);
            Assert.Equal(1, board.ErrorResponses);
            Assert.Equal(2, board.UriVariants);
            Assert.Single(await store.GetTopTrafficPathsAsync(writer.Id, new IisLogFilterCriteria { StatusCode = "404" }, ownerId: "test-member"));
            await store.DeleteAsync(writer.Id, ownerId: "test-member");
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task WorkspaceAnalysisSamplingAndPaths_ExcludeStaticAssetsButKeepPageRequests()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"iis-page-analysis-{Guid.NewGuid():N}");
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Monitoring:DataDirectory"] = directory })
            .Build();
        var store = new IisLogWorkspaceStore(configuration);
        try
        {
            await using var writer = await store.CreateAsync(0, DateTime.UtcNow, CancellationToken.None, "test-member");
            await writer.AppendAsync(
            [
                new ParsedLogRow { Date = "2026-11-16", Time = "01:00:00", Uri = "/resource/css/basic.css", Ip = "192.0.2.1", Status = "200" },
                new ParsedLogRow { Date = "2026-11-16", Time = "01:00:01", Uri = "/resource/css/basic.css", Ip = "192.0.2.1", Status = "200" },
                new ParsedLogRow { Date = "2026-11-16", Time = "01:00:02", Uri = "/JavaScript/app.js?v=1", Ip = "192.0.2.1", Status = "200" },
                new ParsedLogRow { Date = "2026-11-16", Time = "01:00:03", Uri = "/resource/css/old.css", Ip = "192.0.2.1", Status = "304" },
                new ParsedLogRow { Date = "2026-11-16", Time = "01:00:04", Uri = "/Board/Inform.aspx?id=1", Ip = "192.0.2.2", Status = "200" },
                new ParsedLogRow { Date = "2026-11-16", Time = "01:00:05", Uri = "/Account/Profile.aspx.cs", Ip = "192.0.2.3", Status = "404" }
            ], CancellationToken.None);
            await writer.CompleteAsync(CancellationToken.None);

            var paths = await store.GetTopTrafficPathsAsync(writer.Id, new IisLogFilterCriteria(), ownerId: "test-member");
            var sample = await store.GetAnalysisSampleAsync(writer.Id, new IisLogFilterCriteria(), 10, ownerId: "test-member");
            var summary = await store.GetSummaryAsync(writer.Id, new IisLogFilterCriteria(), ownerId: "test-member");

            Assert.Equal(["/Account/Profile.aspx.cs", "/Board/Inform.aspx"], paths.Select(path => path.Path));
            Assert.All(sample, row => Assert.False(row.Uri.Split('?', '#')[0].EndsWith(".css", StringComparison.OrdinalIgnoreCase)));
            Assert.All(sample, row => Assert.False(row.Uri.Split('?', '#')[0].EndsWith(".js", StringComparison.OrdinalIgnoreCase)));
            Assert.Equal(["/Account/Profile.aspx.cs", "/Board/Inform.aspx?id=1"], summary.TopUrls.Select(item => item.Key));
            Assert.Equal(["192.0.2.2", "192.0.2.3"], summary.TopIps.Select(item => item.Key));
            Assert.Equal(4, summary.StaticAssetRequests);
            Assert.Equal(2, summary.ApplicationRequestCount);
            Assert.Equal(["200", "404"], summary.ApplicationStatusCounts.Select(item => item.Key));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}
