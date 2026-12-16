using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class Home
{
    private const int MaxHostSearchLength = 200;
    private List<HostState> _orderedHosts = [];
    private readonly Dictionary<string, HostState> _hostsByName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HostOrderKey> _hostOrderingKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _staleHistoryHostnames = [];
    private string _hostSearch = string.Empty;
    private string HostSearch
    {
        get => _hostSearch;
        set => _hostSearch = LimitHostSearch(value);
    }
    private string HostFilter { get; set; } = "all";
    private int _currentHostPage = 1;

    private readonly record struct HostOrderKey(string Group, int Severity);

    private HostState? SelectedHost => _hostsByName.GetValueOrDefault(CurrentHost);
    private IReadOnlyList<HostState> OrderedHosts => _orderedHosts;

    private int CountFilteredHosts() => _orderedHosts.Count(MatchesHostFilter);

    private (List<HostState> Items, int TotalCount, int CurrentPage) GetFilteredHostPage(int page) =>
        DashboardHostPagination.GetFilteredPage(_orderedHosts, page, MatchesHostFilter);

    private void ResetHostPage() => _currentHostPage = 1;

    private static string LimitHostSearch(string? value) =>
        string.IsNullOrEmpty(value) || value.Length <= MaxHostSearchLength ? value ?? string.Empty : value[..MaxHostSearchLength];

    private void SetHostPage(int page)
    {
        var filteredHostCount = CountFilteredHosts();
        _currentHostPage = DashboardHostPagination.NormalizePage(page, filteredHostCount);
    }

    private void RefreshOrderedHosts()
    {
        var orderingChanged = _hostOrderingKeys.Count != Hosts.Count;
        if (!orderingChanged)
        {
            foreach (var host in Hosts)
            {
                var key = new HostOrderKey(GetServerGroup(host.Info.Hostname), GetHostSeverity(host));
                if (!_hostOrderingKeys.TryGetValue(host.Info.Hostname, out var previous)
                    || previous.Severity != key.Severity
                    || !string.Equals(previous.Group, key.Group, StringComparison.OrdinalIgnoreCase))
                {
                    orderingChanged = true;
                    break;
                }
            }
        }

        if (orderingChanged)
        {
            _orderedHosts = Hosts
                .OrderBy(host => GetServerGroup(host.Info.Hostname), StringComparer.OrdinalIgnoreCase)
                .ThenByDescending(GetHostSeverity)
                .ThenBy(host => host.Info.Hostname, StringComparer.OrdinalIgnoreCase)
                .ToList();

            _hostOrderingKeys.Clear();
            foreach (var host in Hosts)
            {
                _hostOrderingKeys[host.Info.Hostname] = new HostOrderKey(
                    GetServerGroup(host.Info.Hostname),
                    GetHostSeverity(host));
            }

            return;
        }

        for (var index = 0; index < _orderedHosts.Count; index++)
        {
            _orderedHosts[index] = _hostsByName[_orderedHosts[index].Info.Hostname];
        }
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
