using Microsoft.AspNetCore.Components.Web;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Monitoring.Blazor.Components.Pages;

public partial class Home
{
    private const string DashboardView = "DASHBOARD";
    private const string DashboardHostSettingKey = "dashboard.currentHost";
    private const string DashboardChartPanelSettingKey = "dashboard.chartPanel";
    private const int DefaultHistoryWindowMinutes = 180;
    private const int ChartWindowPoints = 120;
    private IReadOnlyList<HostState> Hosts { get; set; } = Array.Empty<HostState>();
    private Dictionary<string, HistorySeries> Histories { get; } = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, HistorySeries> ChartHistories { get; } = new(StringComparer.OrdinalIgnoreCase);
    private string CurrentHost { get; set; } = DashboardView;
    private DetailTab SelectedDetailTab { get; set; } = DetailTab.Overview;
    private ElementReference _overviewTabRef;
    private ElementReference _slowQueriesTabRef;
    private bool AutoRefresh { get; set; } = true;
    private bool IsDashboardLoading { get; set; }
    private string? DashboardError { get; set; }
    private DateTime LastRefreshLocal { get; set; } = DateTime.Now;
    private bool ShowAlertPanel { get; set; } = false;
    private bool ShowSqlAccessPanel { get; set; } = false;
    private ElementReference _alertDialog;
    private DotNetObjectReference<Home>? _alertDialogRef;
    private ElementReference _sqlAccessDialog;
    private DotNetObjectReference<Home>? _sqlDialogRef;
    private bool ShowManageMenu { get; set; } = false;
    private bool IsLoadingSlowQueries { get; set; }
    private bool IsLoadingBlockingQueries { get; set; }
    private bool IsLoadingTopIoQueries { get; set; }
    private long _slowQueryRequestVersion;
    private long _blockingQueryRequestVersion;
    private long _topIoQueryRequestVersion;
    private string? _slowQueryRequestId;
    private string? _blockingQueryRequestId;
    private string? _topIoQueryRequestId;
    private bool _isDisposed;
    private List<SlowQueryRow>? SlowQueries { get; set; }
    private List<BlockingQueryRow>? BlockingQueries { get; set; }
    private List<TopIoQueryRow>? TopIoQueries { get; set; }
    private string? SlowQueryError { get; set; }
    private string? BlockingQueryError { get; set; }
    private string? TopIoError { get; set; }
    private string? SqlTargetStatusMessage { get; set; }
    private bool IsSavingSqlTarget { get; set; }
    private SqlTargetSettings SqlTargetSettings { get; set; } = new();
    private string? SelectedSqlHost { get; set; }
    private int _currentHistoryWindowMinutes = DefaultHistoryWindowMinutes;
    private string NetworkRangePreset { get; set; } = "realtime";
    private DateTime? NetworkRangeStartLocal { get; set; }
    private DateTime? NetworkRangeEndLocal { get; set; }
    private bool NetworkHasData { get; set; } = true;

    private string ResourceRangePreset { get; set; } = "realtime";
    private DateTime? ResourceRangeStartLocal { get; set; }
    private DateTime? ResourceRangeEndLocal { get; set; }
    private bool ResourceHasData { get; set; } = true;
    private AlertSettings AlertSettings { get; set; } = new();
    private IReadOnlyDictionary<string, ServerCatalogEntry> ServerCatalog { get; set; } =
        new Dictionary<string, ServerCatalogEntry>(StringComparer.OrdinalIgnoreCase);
    private List<AlertEventEntity> RecentAlerts { get; set; } = [];
    private HashSet<string> AcknowledgedAlerts { get; } = new(StringComparer.OrdinalIgnoreCase);
    private List<MemberLoginAttemptEntity> RecentLoginFailures { get; set; } = [];
    private bool _pendingNetworkChartUpdate;
    private bool _pendingResourceChartUpdate;
    private bool IsChartLoading { get; set; }
    private ChartPanel SelectedChartPanel { get; set; } = ChartPanel.Network;
    private TimeOnly? MaintenanceWindowStartValue
    {
        get => TryParseTimeOnly(AlertSettings.MaintenanceWindowStart, out var value) ? value : null;
        set => AlertSettings.MaintenanceWindowStart = value?.ToString("HH:mm") ?? string.Empty;
    }

    private TimeOnly? MaintenanceWindowEndValue
    {
        get => TryParseTimeOnly(AlertSettings.MaintenanceWindowEnd, out var value) ? value : null;
        set => AlertSettings.MaintenanceWindowEnd = value?.ToString("HH:mm") ?? string.Empty;
    }

    private static bool TryParseTimeOnly(string? value, out TimeOnly time)
    {
        if (TimeOnly.TryParse(value, out time))
        {
            return true;
        }

        time = default;
        return false;
    }

    private void ShowDashboard()
    {
        InvalidateSqlDiagnostics();
        CurrentHost = DashboardView;
        SelectedDetailTab = DetailTab.Overview;
        ShowSqlAccessPanel = false;
        SelectedSqlHost = null;
        SqlTargetStatusMessage = null;
        IsChartLoading = false;
        _ = JS.InvokeVoidAsync("monitorSettings.set", DashboardHostSettingKey, DashboardView);
    }

    private async Task SelectChartPanel(ChartPanel panel)
    {
        if (SelectedChartPanel == panel)
        {
            return;
        }

        SelectedChartPanel = panel;
        IsChartLoading = true;
        _ = JS.InvokeVoidAsync("monitorSettings.set", DashboardChartPanelSettingKey, panel.ToString());
        if (panel == ChartPanel.Network)
        {
            _pendingNetworkChartUpdate = true;
        }
        else
        {
            _pendingResourceChartUpdate = true;
        }

        await InvokeAsync(StateHasChanged);
    }

    private async Task SelectHost(string host)
    {
        IsChartLoading = true;
        try
        {
            if (!string.Equals(CurrentHost, host, StringComparison.OrdinalIgnoreCase))
            {
                InvalidateSqlDiagnostics();
                Histories.Clear();
                ChartHistories.Clear();
            }

            CurrentHost = host;
            SelectedDetailTab = DetailTab.Overview;
            ShowSqlAccessPanel = false;
            _ = JS.InvokeVoidAsync("monitorSettings.set", DashboardHostSettingKey, host);
            SqlTargetSettings = SlowQueryService.GetSqlTargetSettings(host);
            SqlTargetStatusMessage = null;
            await LoadHistoryAsync(host);
            await ApplyNetworkPresetAsync();
            await ApplyResourcePresetAsync();
            await InvokeAsync(StateHasChanged);
        }
        finally
        {
            IsChartLoading = false;
        }
    }

    private void ToggleAutoRefresh()
    {
        AutoRefresh = !AutoRefresh;
        _ = JS.InvokeVoidAsync("monitorSettings.set", "autoRefresh", AutoRefresh);
    }

    private void ToggleAlertPanel()
    {
        ShowAlertPanel = !ShowAlertPanel;
    }

    private void CloseAlertPanel()
    {
        ShowAlertPanel = false;
    }

    [JSInvokable]
    public Task OnAlertDialogClosedAsync() => InvokeAsync(CloseAlertPanel);

    private void ToggleSqlAccessPanel()
    {
        ShowSqlAccessPanel = !ShowSqlAccessPanel;
        if (ShowSqlAccessPanel && SelectedSqlHost is null && Hosts.Count > 0)
        {
            _ = SelectSqlHost(OrderedHosts.First().Info.Hostname);
        }
    }

    private void CloseSqlAccessPanel()
    {
        ShowSqlAccessPanel = false;
    }

    [JSInvokable]
    public Task OnSqlAccessDialogClosedAsync() => InvokeAsync(() =>
    {
        if (!ShowSqlAccessPanel)
        {
            return;
        }

        ShowSqlAccessPanel = false;
        StateHasChanged();
    });

    private void ToggleManageMenu()
    {
        ShowManageMenu = !ShowManageMenu;
    }

    private void CloseManageMenu()
    {
        ShowManageMenu = false;
    }

    private string SqlIntegratedSecurityChoice
    {
        get => SqlTargetSettings.IntegratedSecurity ? "Y" : "N";
        set => SqlTargetSettings.IntegratedSecurity = string.Equals(value, "Y", StringComparison.OrdinalIgnoreCase);
    }

    private string SqlEncryptChoice
    {
        get => SqlTargetSettings.Encrypt ? "Y" : "N";
        set => SqlTargetSettings.Encrypt = string.Equals(value, "Y", StringComparison.OrdinalIgnoreCase);
    }

    private string SqlTrustCertificateChoice
    {
        get => SqlTargetSettings.TrustServerCertificate ? "Y" : "N";
        set => SqlTargetSettings.TrustServerCertificate = string.Equals(value, "Y", StringComparison.OrdinalIgnoreCase);
    }

    private async Task SelectSqlHost(string host)
    {
        SelectedSqlHost = host;
        SqlTargetSettings = SlowQueryService.GetSqlTargetSettings(host);
        SqlTargetStatusMessage = Language.T($"{host}의 SQL 접근 설정을 불러왔습니다.", $"Loaded SQL access for {host}.");
        ShowSqlAccessPanel = true;
        await InvokeAsync(StateHasChanged);
    }

    private async Task ApplyNetworkPresetAsync()
    {
        if (SelectedHost is null) return;

        IsChartLoading = true;
        var (startLocal, endLocal) = GetPresetRange(NetworkRangePreset);
        NetworkRangeStartLocal = startLocal;
        NetworkRangeEndLocal = endLocal;
        _ = JS.InvokeVoidAsync("monitorSettings.set", DashboardNetworkRangeSettingKey, NetworkRangePreset);
        if (startLocal is not null)
            await EnsureHistoryWindowForRangeAsync(SelectedHost.Info.Hostname, startLocal.Value);

        // StateHasChanged 후 OnAfterRenderAsync에서 처리되도록 플래그 설정
        _pendingNetworkChartUpdate = true;
        await InvokeAsync(StateHasChanged);
    }

    private async Task ApplyResourcePresetAsync()
    {
        if (SelectedHost is null) return;

        IsChartLoading = true;
        var (startLocal, endLocal) = GetPresetRange(ResourceRangePreset);
        ResourceRangeStartLocal = startLocal;
        ResourceRangeEndLocal = endLocal;
        _ = JS.InvokeVoidAsync("monitorSettings.set", DashboardResourceRangeSettingKey, ResourceRangePreset);
        if (startLocal is not null)
            await EnsureHistoryWindowForRangeAsync(SelectedHost.Info.Hostname, startLocal.Value);

        // StateHasChanged 후 OnAfterRenderAsync에서 처리되도록 플래그 설정
        _pendingResourceChartUpdate = true;
        await InvokeAsync(StateHasChanged);
    }

    private void ResetNetworkZoom()
    {
        _ = JS.InvokeVoidAsync("monitorCharts.resetZoom", "network");
    }

    private void ResetResourceZoom()
    {
        _ = JS.InvokeVoidAsync("monitorCharts.resetZoom", "resource");
    }

    private (DateTime? startLocal, DateTime? endLocal) GetPresetRange(string preset)
    {
        if (preset == "realtime")
        {
            return (null, null);
        }

        var endLocal = DateTime.Now;
        var startLocal = preset switch
        {
            "day" => endLocal.AddDays(-1),
            "week" => endLocal.AddDays(-7),
            "month" => endLocal.AddDays(-30),
            "year" => endLocal.AddYears(-1),
            _ => endLocal.AddMinutes(-15)
        };
        return (startLocal, endLocal);
    }

    private async Task HandleDetailTabKeyDown(KeyboardEventArgs args)
    {
        var nextTab = args.Key switch
        {
            "ArrowRight" => SelectedDetailTab == DetailTab.Overview ? DetailTab.SlowQueries : DetailTab.Overview,
            "ArrowLeft" => SelectedDetailTab == DetailTab.SlowQueries ? DetailTab.Overview : DetailTab.SlowQueries,
            "Home" => DetailTab.Overview,
            "End" => DetailTab.SlowQueries,
            _ => (DetailTab?)null
        };

        if (nextTab is null)
        {
            return;
        }

        await SetDetailTab(nextTab.Value);
        if (nextTab == DetailTab.Overview)
        {
            await _overviewTabRef.FocusAsync();
        }
        else
        {
            await _slowQueriesTabRef.FocusAsync();
        }
    }

    private Task SetDetailTab(DetailTab tab)
    {
        SelectedDetailTab = tab;
        if (tab == DetailTab.SlowQueries)
        {
            _ = LoadSlowQueries();
            _ = LoadBlockingQueries();
            _ = LoadTopIoQueries();
        }
        else
        {
            InvalidateSqlDiagnostics();
        }

        return InvokeAsync(StateHasChanged);
    }

    private async Task ManualRefreshAsync()
    {
        RefreshSnapshot();
        await LoadRecentAlertsAsync();
        await LoadRecentLoginFailuresAsync();
        StateHasChanged();
    }

    private string GetServerGroup(string hostname)
    {
        return ServerCatalog.TryGetValue(hostname, out var metadata) ? metadata.Group : string.Empty;
    }

    private IReadOnlyList<string> GetServerTags(string hostname)
    {
        if (!ServerCatalog.TryGetValue(hostname, out var metadata))
        {
            return Array.Empty<string>();
        }

        return metadata.TagList;
    }

    public async ValueTask DisposeAsync()
    {
        _isDisposed = true;
        MonitorState.Changed -= OnStateChanged;
        _stateChangeRefreshCts.Cancel();
        InvalidateSqlDiagnostics();
        _timerCts?.Cancel();
        _refreshTimer?.Dispose();
        if (_refreshLoopTask is not null)
        {
            await _refreshLoopTask;
        }

        _timerCts?.Dispose();
        _alertDialogRef?.Dispose();
        _sqlDialogRef?.Dispose();

        try
        {
            await JS.InvokeVoidAsync("monitorCharts.dispose");
            if (_monitorChartsModule is not null)
            {
                await _monitorChartsModule.DisposeAsync();
                _monitorChartsModule = null;
            }
            if (_accessibleDialogModule is not null)
            {
                await _accessibleDialogModule.DisposeAsync();
                _accessibleDialogModule = null;
            }
            if (_chartLoaderModule is not null)
            {
                await _chartLoaderModule.DisposeAsync();
                _chartLoaderModule = null;
            }
        }
        catch (JSDisconnectedException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    private enum DetailTab
    {
        Overview,
        SlowQueries
    }

    private enum ChartPanel
    {
        Network,
        Resource
    }
}
