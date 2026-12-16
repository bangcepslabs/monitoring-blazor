using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

internal sealed record JavaLogViewSummary(
    int FilteredCount,
    int UniqueLoggerCount,
    IReadOnlyList<KeyValuePair<string, int>> LevelSummary,
    IReadOnlyList<KeyValuePair<string, int>> LoggerSummary,
    IReadOnlyList<JavaLogEntry> PreviewRows)
{
    public bool IsPreviewTruncated => FilteredCount > PreviewRows.Count;
}

internal static class JavaLogViewSummaryBuilder
{
    private const int MaxSearchLength = 200;

    internal static JavaLogViewSummary Build(
        IEnumerable<JavaLogEntry> rows,
        string? levelFilter,
        string? searchText,
        int loggerTake,
        int previewTake)
    {
        var hasLevelFilter = !string.IsNullOrWhiteSpace(levelFilter);
        var searchTerm = string.IsNullOrWhiteSpace(searchText) ? null : searchText.Trim();
        if (searchTerm is not null && searchTerm.Length > MaxSearchLength)
        {
            searchTerm = searchTerm[..MaxSearchLength];
        }
        var levelCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var loggerCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var uniqueLoggers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var previewRows = new List<JavaLogEntry>();
        var filteredCount = 0;

        foreach (var row in rows)
        {
            if (hasLevelFilter && !string.Equals(row.Level, levelFilter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (searchTerm is not null && !MatchesSearch(row, searchTerm))
            {
                continue;
            }

            filteredCount++;
            if (previewRows.Count < previewTake)
            {
                previewRows.Add(row);
            }

            var level = string.IsNullOrWhiteSpace(row.Level) ? "UNKNOWN" : row.Level.ToUpperInvariant();
            LogAnalysisAggregationHelpers.IncrementCount(levelCounts, level);

            if (!string.IsNullOrWhiteSpace(row.Logger))
            {
                LogAnalysisAggregationHelpers.IncrementCount(loggerCounts, row.Logger);
                uniqueLoggers.Add(row.Logger);
            }
        }

        return new JavaLogViewSummary(
            filteredCount,
            uniqueLoggers.Count,
            JavaLogSummaryBuilder.BuildLevelSummary(levelCounts),
            JavaLogSummaryBuilder.BuildLoggerSummary(loggerCounts, loggerTake),
            previewRows);
    }

    private static bool MatchesSearch(JavaLogEntry row, string term)
        => row.Timestamp.Contains(term, StringComparison.OrdinalIgnoreCase)
            || row.Level.Contains(term, StringComparison.OrdinalIgnoreCase)
            || row.Thread.Contains(term, StringComparison.OrdinalIgnoreCase)
            || row.Logger.Contains(term, StringComparison.OrdinalIgnoreCase)
            || row.Message.Contains(term, StringComparison.OrdinalIgnoreCase)
            || row.SourceFile.Contains(term, StringComparison.OrdinalIgnoreCase);
}
