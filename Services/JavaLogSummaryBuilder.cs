using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

internal static class JavaLogSummaryBuilder
{
    private static readonly IComparer<KeyValuePair<string, int>> LoggerBestFirstComparer =
        Comparer<KeyValuePair<string, int>>.Create((left, right) =>
        {
            var countComparison = right.Value.CompareTo(left.Value);
            return countComparison != 0
                ? countComparison
                : Comparer<string>.Default.Compare(left.Key, right.Key);
        });

    internal static List<KeyValuePair<string, int>> BuildLevelSummary(IEnumerable<JavaLogEntry> rows)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            var level = string.IsNullOrWhiteSpace(row.Level) ? "UNKNOWN" : row.Level.ToUpperInvariant();
            LogAnalysisAggregationHelpers.IncrementCount(counts, level);
        }

        return BuildLevelSummary(counts);
    }

    internal static List<KeyValuePair<string, int>> BuildLevelSummary(IReadOnlyDictionary<string, int> counts)
    {
        return counts
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key)
            .Select(pair => new KeyValuePair<string, int>(pair.Key, pair.Value))
            .ToList();
    }

    internal static List<KeyValuePair<string, int>> BuildLoggerSummary(IEnumerable<JavaLogEntry> rows, int take)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (!string.IsNullOrWhiteSpace(row.Logger))
            {
                LogAnalysisAggregationHelpers.IncrementCount(counts, row.Logger);
            }
        }

        return BuildLoggerSummary(counts, take);
    }

    internal static List<KeyValuePair<string, int>> BuildLoggerSummary(IReadOnlyDictionary<string, int> counts, int take)
    {
        return LogAnalysisAggregationHelpers.KeepTop(
            counts.Select(pair => new KeyValuePair<string, int>(pair.Key, pair.Value)),
            take,
            LoggerBestFirstComparer);
    }
}
