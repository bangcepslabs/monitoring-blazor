using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed record LogTrafficPath(string Path, long Requests, long UniqueIps, long ErrorResponses, long UriVariants);

public static class LogTrafficPathSummaryService
{
    private static readonly IComparer<LogTrafficPath> TrafficPathBestFirstComparer = Comparer<LogTrafficPath>.Create((left, right) =>
    {
        var requestComparison = right.Requests.CompareTo(left.Requests);
        return requestComparison != 0
            ? requestComparison
            : StringComparer.OrdinalIgnoreCase.Compare(left.Path, right.Path);
    });

    private static readonly string[] StaticAssetExtensionValues =
    [
        ".css", ".js", ".mjs", ".map", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".svg", ".ico", ".bmp",
        ".woff", ".woff2", ".ttf", ".otf", ".eot", ".mp4", ".webm", ".mp3", ".wav", ".pdf"
    ];
    public static IReadOnlyList<string> StaticAssetExtensions => StaticAssetExtensionValues;
    public static List<LogTrafficPath> SummarizePaths(
        IEnumerable<ParsedLogRow> rows,
        int take = 15,
        CancellationToken cancellationToken = default)
    {
        var paths = new Dictionary<string, TrafficPathAccumulator>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(row.Uri) || IsStaticAssetPath(row.Uri)) continue;

            var path = NormalizePath(row.Uri);
            if (!paths.TryGetValue(path, out var accumulator))
            {
                accumulator = new TrafficPathAccumulator(path);
                paths.Add(path, accumulator);
            }

            accumulator.Add(row);
        }

        return LogAnalysisAggregationHelpers.KeepTop(
            paths.Values.Select(path => path.ToSummary()),
            Math.Max(1, take),
            TrafficPathBestFirstComparer);
    }

    private sealed class TrafficPathAccumulator(string path)
    {
        private readonly HashSet<string> _ips = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _uris = new(StringComparer.OrdinalIgnoreCase);
        private long _requests;
        private long _errorResponses;

        public void Add(ParsedLogRow row)
        {
            _requests++;
            if (!string.IsNullOrWhiteSpace(row.Ip)) _ips.Add(row.Ip);
            if (!string.IsNullOrWhiteSpace(row.Uri)) _uris.Add(row.Uri);
            if (row.Status.StartsWith("4", StringComparison.Ordinal) || row.Status.StartsWith("5", StringComparison.Ordinal))
            {
                _errorResponses++;
            }
        }

        public LogTrafficPath ToSummary() => new(path, _requests, _ips.Count, _errorResponses, _uris.Count);
    }

    private static string NormalizePath(string uri)
    {
        var path = uri.Trim();
        var queryIndex = path.IndexOf('?');
        var fragmentIndex = path.IndexOf('#');
        var endIndex = queryIndex < 0 ? fragmentIndex : fragmentIndex < 0 ? queryIndex : Math.Min(queryIndex, fragmentIndex);
        return endIndex >= 0 ? path[..endIndex] : path;
    }

    public static bool IsStaticAssetPath(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri)) return false;
        var path = NormalizePath(uri);
        return StaticAssetExtensionValues.Any(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
    }

}
