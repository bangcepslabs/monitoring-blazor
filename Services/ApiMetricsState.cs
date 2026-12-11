using System.Collections.Concurrent;

namespace Monitoring.Blazor.Services;

public sealed record ApiMetricSnapshot(string Path, long Requests, long Errors, double AverageMs);

public sealed class ApiMetricsState
{
    private const int MaxUniquePaths = 500;
    private const int MaxPathLength = 500;
    private const string OverflowPath = "/api/_other";

    private readonly object _sync = new();
    private sealed class Counter { public long Requests; public long Errors; public long TotalMs; }
    private readonly ConcurrentDictionary<string, Counter> _counters = new(StringComparer.OrdinalIgnoreCase);

    public void Record(string path, int statusCode, double elapsedMs)
    {
        lock (_sync)
        {
            var counter = GetCounter(path);
            Interlocked.Increment(ref counter.Requests);
            if (statusCode >= 400) Interlocked.Increment(ref counter.Errors);
            Interlocked.Add(ref counter.TotalMs, (long)Math.Round(elapsedMs));
        }
    }

    public IReadOnlyList<ApiMetricSnapshot> GetSnapshot() => _counters.Select(pair =>
    {
        var counter = pair.Value;
        var requests = Interlocked.Read(ref counter.Requests);
        return new ApiMetricSnapshot(pair.Key, requests, Interlocked.Read(ref counter.Errors), requests == 0 ? 0 : (double)Interlocked.Read(ref counter.TotalMs) / requests);
    }).OrderByDescending(x => x.Requests).ToList();

    public IReadOnlyList<ApiMetricSnapshot> TakeSnapshotAndReset()
    {
        lock (_sync)
        {
            var snapshot = GetSnapshot();
            _counters.Clear();
            return snapshot;
        }
    }

    public void Restore(IReadOnlyList<ApiMetricSnapshot> snapshots)
    {
        lock (_sync)
        {
            foreach (var snapshot in snapshots)
            {
                var counter = GetCounter(snapshot.Path);
                Interlocked.Add(ref counter.Requests, snapshot.Requests);
                Interlocked.Add(ref counter.Errors, snapshot.Errors);
                Interlocked.Add(ref counter.TotalMs, (long)Math.Round(snapshot.AverageMs * snapshot.Requests));
            }
        }
    }

    private Counter GetCounter(string path)
    {
        var normalizedPath = NormalizePath(path);
        if (!_counters.ContainsKey(normalizedPath) && _counters.Count >= MaxUniquePaths - 1)
        {
            normalizedPath = OverflowPath;
        }

        return _counters.GetOrAdd(normalizedPath, _ => new Counter());
    }

    private static string NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "/api/_unmatched";
        }

        var normalizedPath = path.Trim();
        var queryIndex = normalizedPath.IndexOfAny(['?', '#']);
        if (queryIndex >= 0)
        {
            normalizedPath = normalizedPath[..queryIndex];
        }

        if (normalizedPath.Length == 0)
        {
            return "/api/_unmatched";
        }

        return normalizedPath.Length <= MaxPathLength
            ? normalizedPath
            : normalizedPath[..MaxPathLength];
    }
}
