namespace Monitoring.Blazor.Services;

internal static class DashboardHistoryCachePruner
{
    public static int PruneInactiveHosts<TValue, THost>(
        IDictionary<string, TValue> historyCache,
        IReadOnlyDictionary<string, THost> activeHosts,
        List<string> scratch)
    {
        ArgumentNullException.ThrowIfNull(historyCache);
        ArgumentNullException.ThrowIfNull(activeHosts);
        ArgumentNullException.ThrowIfNull(scratch);

        scratch.Clear();
        foreach (var hostname in historyCache.Keys)
        {
            if (!activeHosts.ContainsKey(hostname))
            {
                scratch.Add(hostname);
            }
        }

        foreach (var hostname in scratch)
        {
            historyCache.Remove(hostname);
        }

        return scratch.Count;
    }
}
