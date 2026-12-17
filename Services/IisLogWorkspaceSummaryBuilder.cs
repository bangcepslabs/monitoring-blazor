namespace Monitoring.Blazor.Services;

public sealed record IisLogWorkspaceSummaryData(
    long TotalRows,
    long UniqueIps,
    long UniqueUrls,
    long ApplicationRequestCount,
    long ApplicationUniqueIps,
    long ApplicationUniqueUrls,
    long StaticAssetRequests,
    IReadOnlyList<KeyValuePair<string, long>> StatusCounts,
    IReadOnlyList<KeyValuePair<string, long>> ApplicationStatusCounts,
    IReadOnlyList<KeyValuePair<string, long>> ApplicationUrlCounts,
    IReadOnlyList<KeyValuePair<string, long>> ApplicationIpCounts);

public static class IisLogWorkspaceSummaryBuilder
{
    private static readonly IComparer<KeyValuePair<string, long>> CountBestFirstComparer =
        Comparer<KeyValuePair<string, long>>.Create((left, right) =>
        {
            var countComparison = right.Value.CompareTo(left.Value);
            return countComparison != 0
                ? countComparison
                : StringComparer.Ordinal.Compare(left.Key, right.Key);
        });

    public static IisLogWorkspaceSummary Build(IisLogWorkspaceSummaryData data)
    {
        ArgumentNullException.ThrowIfNull(data);

        return new IisLogWorkspaceSummary(
            data.TotalRows,
            data.UniqueIps,
            data.UniqueUrls,
            SortCounts(data.StatusCounts),
            SortCounts(data.ApplicationUrlCounts, 8),
            SortCounts(data.ApplicationIpCounts, 5),
            data.StaticAssetRequests)
        {
            ApplicationRequestCount = data.ApplicationRequestCount,
            ApplicationUniqueIps = data.ApplicationUniqueIps,
            ApplicationUniqueUrls = data.ApplicationUniqueUrls,
            ApplicationStatusCounts = SortCounts(data.ApplicationStatusCounts)
        };
    }

    private static List<KeyValuePair<string, long>> SortCounts(
        IEnumerable<KeyValuePair<string, long>> counts,
        int take = 0)
    {
        if (take > 0)
        {
            return LogAnalysisAggregationHelpers.KeepTop(counts, take, CountBestFirstComparer);
        }

        var ordered = counts.OrderByDescending(item => item.Value)
            .ThenBy(item => item.Key, StringComparer.Ordinal);
        return ordered.ToList();
    }
}
