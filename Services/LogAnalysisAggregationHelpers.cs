namespace Monitoring.Blazor.Services;

internal static class LogAnalysisAggregationHelpers
{
    internal static IComparer<LogCountItem> LogCountBestFirstComparer { get; } = new LogCountBestFirstComparerImpl();
    private static IComparer<KeyValuePair<string, int>> CountPairBestFirstComparer { get; } = Comparer<KeyValuePair<string, int>>.Create((left, right) =>
    {
        var countComparison = right.Value.CompareTo(left.Value);
        return countComparison != 0
            ? countComparison
            : StringComparer.OrdinalIgnoreCase.Compare(left.Key, right.Key);
    });

    internal static void IncrementCount(Dictionary<string, int> counts, string value)
    {
        counts.TryGetValue(value, out var count);
        counts[value] = count + 1;
    }

    internal static List<LogCountItem> KeepTopCounts(IReadOnlyDictionary<string, int> counts, int take)
        => KeepTop(counts, take, CountPairBestFirstComparer)
            .Select(pair => new LogCountItem(pair.Key, pair.Value))
            .ToList();

    internal static List<T> KeepTop<T>(IEnumerable<T> candidates, int take, IComparer<T> bestFirstComparer)
    {
        if (take <= 0)
        {
            return [];
        }

        var worstFirstComparer = Comparer<T>.Create((left, right) => bestFirstComparer.Compare(right, left));
        var topItems = new PriorityQueue<T, T>(worstFirstComparer);
        foreach (var candidate in candidates)
        {
            if (topItems.Count < take)
            {
                topItems.Enqueue(candidate, candidate);
            }
            else if (bestFirstComparer.Compare(candidate, topItems.Peek()) < 0)
            {
                topItems.Dequeue();
                topItems.Enqueue(candidate, candidate);
            }
        }

        return topItems.UnorderedItems
            .Select(item => item.Element)
            .OrderBy(item => item, bestFirstComparer)
            .ToList();
    }

    private sealed class LogCountBestFirstComparerImpl : IComparer<LogCountItem>
    {
        public int Compare(LogCountItem? left, LogCountItem? right)
        {
            if (ReferenceEquals(left, right)) return 0;
            if (left is null) return 1;
            if (right is null) return -1;

            var comparison = right.Count.CompareTo(left.Count);
            return comparison != 0
                ? comparison
                : StringComparer.OrdinalIgnoreCase.Compare(left.Value, right.Value);
        }
    }
}
