using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class Home
{
    private List<HostState> _orderedHosts = [];
    private readonly Dictionary<string, HostState> _hostsByName = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _staleHistoryHostnames = [];
    private string HostSearch { get; set; } = string.Empty;
    private string HostFilter { get; set; } = "all";
    private int _currentHostPage = 1;

    private HostState? SelectedHost => _hostsByName.GetValueOrDefault(CurrentHost);
    private IReadOnlyList<HostState> OrderedHosts => _orderedHosts;

    private int CountFilteredHosts() => _orderedHosts.Count(MatchesHostFilter);

    private List<HostState> GetFilteredHostPage(int page) => _orderedHosts
        .Where(MatchesHostFilter)
        .Skip((page - 1) * DashboardHostPagination.PageSize)
        .Take(DashboardHostPagination.PageSize)
        .ToList();

    private void ResetHostPage() => _currentHostPage = 1;

    private void SetHostPage(int page)
    {
        var filteredHostCount = CountFilteredHosts();
        _currentHostPage = DashboardHostPagination.NormalizePage(page, filteredHostCount);
    }

    private bool MatchesHostFilter(HostState host)
    {
        var searchMatches = string.IsNullOrWhiteSpace(HostSearch)
            || host.Info.Hostname.Contains(HostSearch, StringComparison.OrdinalIgnoreCase)
            || host.Info.Ip.Contains(HostSearch, StringComparison.OrdinalIgnoreCase);
        if (!searchMatches)
        {
            return false;
        }

        return HostFilter switch
        {
            "online" => host.IsOnline,
            "offline" => !host.IsOnline,
            "warning" => host.IsOnline && IsWarning(host.Info),
            "critical" => host.IsOnline && IsCritical(host.Info),
            _ => true
        };
    }
}
