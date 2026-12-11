using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class ServerCompare
{
    private readonly List<CompareRow> _rows = [];

    protected override void OnInitialized()
    {
        Reload();
    }

    private void Reload()
    {
        _rows.Clear();
        var hosts = MonitorState.GetSnapshot(TimeSpan.FromSeconds(15));
        var catalog = ServerCatalogRepository.LoadAll();
        var alertOverrides = Configuration.GetSection("Monitoring:Alerts:Overrides").Get<Dictionary<string, AlertSettingsOverride>>() ?? new(StringComparer.OrdinalIgnoreCase);

        foreach (var host in hosts)
        {
            catalog.TryGetValue(host.Info.Hostname, out var metadata);
            var sqlTarget = SlowQueryService.GetSqlTargetSettings(host.Info.Hostname);
            var hasSqlTarget = !string.IsNullOrWhiteSpace(sqlTarget.Server);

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
                SqlServer = hasSqlTarget ? sqlTarget.Server : string.Empty,
                SqlDatabase = hasSqlTarget ? sqlTarget.Database : string.Empty,
                HasAlertOverride = alertOverrides.ContainsKey(host.Info.Hostname)
            });
        }
    }

    private Task ReloadAsync()
    {
        Reload();
        return InvokeAsync(StateHasChanged);
    }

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
