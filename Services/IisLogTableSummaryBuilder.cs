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
    private readonly LogAnalysisDetectionRules _detectionRules;

    public IisLogTableSummaryBuilder(LogAnalysisRuntimeSettings settings)
    {
        _detectionRules = new LogAnalysisDetectionRules(settings);
    }

    internal IisLogTableSummary Build(IReadOnlyCollection<ParsedLogRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var statusSummary = rows
            .Where(row => !string.IsNullOrWhiteSpace(row.Status))
            .GroupBy(row => row.Status)
            .Select(group => new KeyValuePair<string, long>(group.Key, group.LongCount()))
            .OrderByDescending(item => item.Value)
            .ThenBy(item => item.Key, StringComparer.Ordinal)
            .ToList();

        var topUrls = rows
            .Where(row => !string.IsNullOrWhiteSpace(row.Uri))
            .GroupBy(row => row.Uri)
            .Select(group => new KeyValuePair<string, long>(group.Key, group.LongCount()))
            .OrderByDescending(item => item.Value)
            .Take(8)
            .ToList();

        var topIpAccess = rows
            .Where(row => !LogAnalysisPresentationService.IsStaticAssetPath(row.Uri)
                && !_detectionRules.IsExcludedAnalysisIp(row.Ip)
                && !string.IsNullOrWhiteSpace(row.Ip))
            .GroupBy(row => row.Ip.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(group => new LogCountItem(group.Key, group.Count()))
            .OrderByDescending(item => item.Count)
            .ThenBy(item => item.Value, StringComparer.OrdinalIgnoreCase)
            .Take(5)
            .ToList();

        var uniqueIpCount = rows
            .Select(row => row.Ip)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .LongCount();
        var uniqueUrlCount = rows
            .Select(row => row.Uri)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .LongCount();

        return new IisLogTableSummary(statusSummary, topUrls, topIpAccess, uniqueIpCount, uniqueUrlCount);
    }
}
