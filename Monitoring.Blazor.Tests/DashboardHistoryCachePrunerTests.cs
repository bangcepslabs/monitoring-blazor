using Monitoring.Blazor.Services;
using Xunit;

namespace Monitoring.Blazor.Tests;

public sealed class DashboardHistoryCachePrunerTests
{
    [Fact]
    public void PruneInactiveHosts_RemovesStaleHistoryAndReusesScratchBuffer()
    {
        var cache = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["old-host"] = 1,
            ["active-host"] = 2
        };
        var activeHostnames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ACTIVE-HOST" };
        var scratch = new List<string> { "previous-run" };

        var removed = DashboardHistoryCachePruner.PruneInactiveHosts(cache, activeHostnames, scratch);

        Assert.Equal(1, removed);
        Assert.False(cache.ContainsKey("old-host"));
        Assert.Equal(2, cache["active-host"]);
        Assert.Equal(["old-host"], scratch);

        var removedOnSecondRun = DashboardHistoryCachePruner.PruneInactiveHosts(cache, activeHostnames, scratch);

        Assert.Equal(0, removedOnSecondRun);
        Assert.Empty(scratch);
    }
}
