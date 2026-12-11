using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class JavaLogSummaryBuilderTests
{
    [Fact]
    public void BuildLevelSummary_NormalizesLevelsAndCountsMissingValues()
    {
        var rows = new List<JavaLogEntry>
        {
            new() { Level = "error" },
            new() { Level = "ERROR" },
            new() { Level = "INFO" },
            new() { Level = "info" },
            new() { Level = "warn" },
            new() { Level = " " }
        };

        var result = JavaLogSummaryBuilder.BuildLevelSummary(rows);

        Assert.Equal(
            new[]
            {
                new KeyValuePair<string, int>("ERROR", 2),
                new KeyValuePair<string, int>("INFO", 2),
                new KeyValuePair<string, int>("UNKNOWN", 1),
                new KeyValuePair<string, int>("WARN", 1)
            },
            result);
    }

    [Fact]
    public void BuildLoggerSummary_ReturnsOnlyHighestCountsAndOrdersTiesByName()
    {
        var rows = new List<JavaLogEntry>
        {
            new() { Logger = "beta" },
            new() { Logger = "alpha" },
            new() { Logger = "gamma" },
            new() { Logger = "beta" },
            new() { Logger = "alpha" },
            new() { Logger = "gamma" },
            new() { Logger = "gamma" },
            new() { Logger = "" }
        };

        var result = JavaLogSummaryBuilder.BuildLoggerSummary(rows, 2);

        Assert.Equal(
            new[]
            {
                new KeyValuePair<string, int>("gamma", 3),
                new KeyValuePair<string, int>("alpha", 2)
            },
            result);
    }

    [Fact]
    public void BuildLoggerSummary_TreatsLoggerNamesWithDifferentCaseAsDifferentValues()
    {
        var rows = new List<JavaLogEntry>
        {
            new() { Logger = "alpha" },
            new() { Logger = "ALPHA" },
            new() { Logger = "alpha" }
        };

        var result = JavaLogSummaryBuilder.BuildLoggerSummary(rows, 5);

        Assert.Equal(2, result.Count);
        Assert.Contains(new KeyValuePair<string, int>("alpha", 2), result);
        Assert.Contains(new KeyValuePair<string, int>("ALPHA", 1), result);
    }
}
