using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

internal sealed record IisLogTableSummary(
    List<KeyValuePair<string, long>> StatusSummary,
    List<KeyValuePair<string, long>> TopUrls,
    List<LogCountItem> TopIpAccess,
    long UniqueIpCount,
    long UniqueUrlCount);

internal sealed class IisLogTableSummaryBuilder
{
    private readonly record struct TopUrlEntry(string Url, long Count, int FirstSeen);

    private static readonly IComparer<TopUrlEntry> TopUrlBestFirstComparer = Comparer<TopUrlEntry>.Create((left, right) =>
    {
        var countComparison = right.Count.CompareTo(left.Count);
        return countComparison != 0 ? countComparison : left.FirstSeen.CompareTo(right.FirstSeen);
    });

    private readonly LogAnalysisDetectionRules _detectionRules;

    public IisLogTableSummaryBuilder(LogAnalysisRuntimeSettings settings)
    {
        _detectionRules = new LogAnalysisDetectionRules(settings);
    }

    internal IisLogTableSummary Build(IReadOnlyCollection<ParsedLogRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var statusCounts = new Dictionary<string, long>(StringComparer.Ordinal);
        var urlCounts = new Dictionary<string, (long Count, int FirstSeen)>(StringComparer.Ordinal);
        var ipCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var uniqueIps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var uniqueUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rowIndex = 0;

        foreach (var row in rows)
        {
            if (!string.IsNullOrWhiteSpace(row.Status))
            {
                statusCounts[row.Status] = statusCounts.GetValueOrDefault(row.Status) + 1;
            }

            if (!string.IsNullOrWhiteSpace(row.Uri))
            {
                uniqueUrls.Add(row.Uri);
                if (urlCounts.TryGetValue(row.Uri, out var count))
                {
                    urlCounts[row.Uri] = (count.Count + 1, count.FirstSeen);
                }
                else
                {
                    urlCounts[row.Uri] = (1, rowIndex);
                }
            }

            if (!string.IsNullOrWhiteSpace(row.Ip))
            {
                uniqueIps.Add(row.Ip);
                if (!LogAnalysisPresentationService.IsStaticAssetPath(row.Uri)
                    && !_detectionRules.IsExcludedAnalysisIp(row.Ip))
                {
                    var normalizedIp = row.Ip.Trim();
                    ipCounts[normalizedIp] = ipCounts.GetValueOrDefault(normalizedIp) + 1;
                }
            }

            rowIndex++;
        }

        var statusSummary = statusCounts
            .Select(pair => new KeyValuePair<string, long>(pair.Key, pair.Value))
            .OrderByDescending(item => item.Value)
            .ThenBy(item => item.Key, StringComparer.Ordinal)
            .ToList();

        var topUrls = LogAnalysisAggregationHelpers.KeepTop(
            urlCounts.Select(pair => new TopUrlEntry(pair.Key, pair.Value.Count, pair.Value.FirstSeen)),
            8,
            TopUrlBestFirstComparer)
            .Select(item => new KeyValuePair<string, long>(item.Url, item.Count))
            .ToList();

        var topIpAccess = LogAnalysisAggregationHelpers.KeepTop(
            ipCounts.Select(pair => new LogCountItem(pair.Key, pair.Value)),
            5,
            LogAnalysisAggregationHelpers.LogCountBestFirstComparer);

        return new IisLogTableSummary(statusSummary, topUrls, topIpAccess, uniqueIps.Count, uniqueUrls.Count);
    }
}
