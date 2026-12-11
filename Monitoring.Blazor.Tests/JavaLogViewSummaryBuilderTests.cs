using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class JavaLogViewSummaryBuilderTests
{
    [Fact]
    public void Build_FiltersAndAggregatesRowsInOnePassWhileLimitingPreview()
    {
        var enumerationCount = 0;
        IEnumerable<JavaLogEntry> CreateRows()
        {
            enumerationCount++;
            yield return new JavaLogEntry { Level = "ERROR", Logger = "alpha", Thread = "worker-1" };
            yield return new JavaLogEntry { Level = "ERROR", Logger = "ALPHA", Thread = "worker-2" };
            yield return new JavaLogEntry { Level = "WARN", Logger = "beta", Thread = "worker-3" };
            yield return new JavaLogEntry { Level = "ERROR", Logger = "beta", Thread = "main" };
        }

        var result = JavaLogViewSummaryBuilder.Build(
            CreateRows(),
            levelFilter: "error",
            searchText: " worker ",
            loggerTake: 8,
            previewTake: 1);

        Assert.Equal(2, result.FilteredCount);
        Assert.Equal(1, result.UniqueLoggerCount);
        Assert.True(result.IsPreviewTruncated);
        Assert.Equal(new KeyValuePair<string, int>("ERROR", 2), Assert.Single(result.LevelSummary));
        Assert.Equal(2, result.LoggerSummary.Count);
        Assert.Contains(new KeyValuePair<string, int>("alpha", 1), result.LoggerSummary);
        Assert.Contains(new KeyValuePair<string, int>("ALPHA", 1), result.LoggerSummary);
        Assert.Equal("alpha", Assert.Single(result.PreviewRows).Logger);
        Assert.Equal(1, enumerationCount);
    }

    [Fact]
    public void Build_MarksPreviewCompleteWhenItContainsEveryFilteredRow()
    {
        var result = JavaLogViewSummaryBuilder.Build(
            [new JavaLogEntry { Level = "INFO", Logger = "alpha" }],
            levelFilter: null,
            searchText: null,
            loggerTake: 8,
            previewTake: 500);

        Assert.False(result.IsPreviewTruncated);
    }
}
