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
        var ordered = counts.OrderByDescending(item => item.Value)
            .ThenBy(item => item.Key, StringComparer.Ordinal);
        return (take > 0 ? ordered.Take(take) : ordered).ToList();
    }
}
