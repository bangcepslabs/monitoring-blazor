using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class ServerCompare
{
    private readonly List<CompareRow> _rows = [];
    private int _currentPage = 1;
    private int CurrentPage => DashboardHostPagination.NormalizePage(_currentPage, _rows.Count);
    private int PageCount => DashboardHostPagination.GetPageCount(_rows.Count);
    private int FirstVisibleRow => _rows.Count == 0 ? 0 : ((CurrentPage - 1) * DashboardHostPagination.PageSize) + 1;
    private int LastVisibleRow => Math.Min(CurrentPage * DashboardHostPagination.PageSize, _rows.Count);
    private IReadOnlyList<CompareRow> PageRows => DashboardHostPagination.GetPage(_rows, CurrentPage);

    protected override void OnInitialized()
    {
        Reload();
    }

    private void Reload()
    {
        _rows.Clear();
        var hosts = MonitorState.GetSnapshot(TimeSpan.FromSeconds(15));
        var catalog = ServerCatalogRepository.LoadSnapshot();
        var sqlTargets = SlowQueryService.GetSqlTargetSummaries(hosts.Select(host => host.Info.Hostname));
        var alertOverrides = Configuration.GetSection("Monitoring:Alerts:Overrides").Get<Dictionary<string, AlertSettingsOverride>>() ?? new(StringComparer.OrdinalIgnoreCase);

        foreach (var host in hosts)
        {
            catalog.TryGetValue(host.Info.Hostname, out var metadata);
            sqlTargets.TryGetValue(host.Info.Hostname, out var sqlTarget);
            var hasSqlTarget = sqlTarget is not null;

            _rows.Add(new CompareRow
            {
                Hostname = host.Info.Hostname,
                Ip = host.Info.Ip,
                IsOnline = host.IsOnline,
                Group = metadata?.Group ?? string.Empty,
                Tags = metadata?.Tags ?? string.Empty,
                Cpu = host.Info.Dynamic.CpuInfo.Usage,
                Memory = host.Info.Dynamic.MemoryInfo.Usage,
                Disk = host.Info.Dynamic.DiskInfo.Percent,
                TargetUrl = host.Info.TargetUrl,
                HasSqlTarget = hasSqlTarget,
                SqlServer = sqlTarget?.Server ?? string.Empty,
                SqlDatabase = sqlTarget?.Database ?? string.Empty,
                HasAlertOverride = alertOverrides.ContainsKey(host.Info.Hostname)
            });
        }
    }

    private Task ReloadAsync()
    {
        Reload();
        return InvokeAsync(StateHasChanged);
    }

    private void SetPage(int page) =>
        _currentPage = DashboardHostPagination.NormalizePage(page, _rows.Count);

    private static string DisplayOrDash(string? value) => string.IsNullOrWhiteSpace(value) ? "-" : value;

    private sealed class CompareRow
    {
        public string Hostname { get; set; } = string.Empty;
        public string Ip { get; set; } = string.Empty;
        public bool IsOnline { get; set; }
        public string Group { get; set; } = string.Empty;
        public string Tags { get; set; } = string.Empty;
        public double Cpu { get; set; }
        public double Memory { get; set; }
        public double Disk { get; set; }
        public string? TargetUrl { get; set; }
        public bool HasSqlTarget { get; set; }
        public string SqlServer { get; set; } = string.Empty;
        public string SqlDatabase { get; set; } = string.Empty;
        public bool HasAlertOverride { get; set; }
    }
}
