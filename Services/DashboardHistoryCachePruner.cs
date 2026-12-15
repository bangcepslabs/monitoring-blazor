namespace Monitoring.Blazor.Services;

internal static class DashboardHistoryCachePruner
{
    public static int PruneInactiveHosts<TValue>(
        IDictionary<string, TValue> historyCache,
        IReadOnlySet<string> activeHostnames,
        List<string> scratch)
    {
        ArgumentNullException.ThrowIfNull(historyCache);
        ArgumentNullException.ThrowIfNull(activeHostnames);
        ArgumentNullException.ThrowIfNull(scratch);

        scratch.Clear();
        foreach (var hostname in historyCache.Keys)
        {
            if (!activeHostnames.Contains(hostname))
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
