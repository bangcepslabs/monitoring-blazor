using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class OllamaAnalysisStoreTests
{
    [Fact]
    public async Task LoadRecent_DoesNotReturnLatestAliasAsHistoryEntry()
    {
        await using var fixture = await AnalysisStoreFixture.CreateAsync();
        await fixture.Store.SaveAsync(CreateEntry("one result", new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc)), CancellationToken.None);

        var recent = fixture.Store.LoadRecent();

        Assert.Single(recent);
        Assert.Equal("one result", recent[0].Response);
    }

    [Fact]
    public async Task SaveAsync_TwoEntriesWithSameTimestamp_PreservesBothHistoryFiles()
    {
        await using var fixture = await AnalysisStoreFixture.CreateAsync();
        var timestamp = new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);
        await fixture.Store.SaveAsync(CreateEntry("first result", timestamp), CancellationToken.None);
        await fixture.Store.SaveAsync(CreateEntry("second result", timestamp), CancellationToken.None);

        var recentResponses = fixture.Store.LoadRecent().Select(entry => entry.Response).ToHashSet(StringComparer.Ordinal);

        Assert.Equal(2, recentResponses.Count);
        Assert.Contains("first result", recentResponses);
        Assert.Contains("second result", recentResponses);
    }

    [Fact]
    public async Task SaveAsync_OlderEntryDoesNotReplaceLatestResult()
    {
        await using var fixture = await AnalysisStoreFixture.CreateAsync();
        var newerTimestamp = new DateTime(2026, 12, 15, 12, 0, 1, DateTimeKind.Utc);
        var olderTimestamp = newerTimestamp.AddSeconds(-1);
        await fixture.Store.SaveAsync(CreateEntry("newer result", newerTimestamp), CancellationToken.None);

        await fixture.Store.SaveAsync(CreateEntry("older result", olderTimestamp), CancellationToken.None);

        var latest = fixture.Store.LoadLatest();
        Assert.NotNull(latest);
        Assert.Equal("newer result", latest.Response);
        Assert.Equal(newerTimestamp, latest.TimestampUtc);
    }

    [Fact]
    public async Task SaveAsync_PropagatesCallerCancellation()
    {
        await using var fixture = await AnalysisStoreFixture.CreateAsync();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => fixture.Store.SaveAsync(CreateEntry("cancelled result", DateTime.UtcNow), cancellation.Token));
    }

    private static OllamaAnalysisEntry CreateEntry(string response, DateTime timestamp) => new()
    {
        TimestampUtc = timestamp,
        Source = "manual",
        Prompt = "test prompt",
        Response = response
    };

    private sealed class AnalysisStoreFixture(string rootPath, OllamaAnalysisStore store) : IAsyncDisposable
    {
        public OllamaAnalysisStore Store { get; } = store;

        public static Task<AnalysisStoreFixture> CreateAsync()
        {
            var rootPath = Path.Combine(Path.GetTempPath(), $"opseye-ollama-analysis-{Guid.NewGuid():N}");
            var analysisFolder = Path.Combine(rootPath, "analysis");
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Monitoring:DataDirectory"] = Path.Combine(rootPath, "data"),
                    ["Monitoring:Ollama:AnalysisOutputFolder"] = analysisFolder
                })
                .Build();
            var store = new OllamaAnalysisStore(
                configuration,
                new RuntimeSettingsRepository(configuration),
                NullLogger<OllamaAnalysisStore>.Instance);
            return Task.FromResult(new AnalysisStoreFixture(rootPath, store));
        }

        public ValueTask DisposeAsync()
        {
            if (Directory.Exists(rootPath))
            {
                Directory.Delete(rootPath, recursive: true);
            }

            return ValueTask.CompletedTask;
        }
    }
}
