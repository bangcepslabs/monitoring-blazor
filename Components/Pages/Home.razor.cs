using System.Globalization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using System.Text.Json;

namespace Monitoring.Blazor.Components.Pages;

public partial class Home
{
    private const string DashboardView = "DASHBOARD";
    private const string DashboardHostSettingKey = "dashboard.currentHost";
    private const string DashboardChartPanelSettingKey = "dashboard.chartPanel";
    private const string DashboardNetworkRangeSettingKey = "dashboard.networkRangePreset";
    private const string DashboardResourceRangeSettingKey = "dashboard.resourceRangePreset";
    private const int DefaultHistoryWindowMinutes = 180;
    private const int ChartWindowPoints = 120;
    private readonly TimeSpan _offlineThreshold = TimeSpan.FromSeconds(15);
    private PeriodicTimer? _refreshTimer;
    private CancellationTokenSource? _timerCts;
    private List<HostState> Hosts { get; set; } = [];
    private List<HostState> _orderedHosts = [];
    private readonly Dictionary<string, HostState> _hostsByName = new(StringComparer.OrdinalIgnoreCase);
    private string HostSearch { get; set; } = string.Empty;
    private string HostFilter { get; set; } = "all";
    private Dictionary<string, HistorySeries> Histories { get; } = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, HistorySeries> ChartHistories { get; } = new(StringComparer.OrdinalIgnoreCase);
    private string CurrentHost { get; set; } = DashboardView;
    private DetailTab SelectedDetailTab { get; set; } = DetailTab.Overview;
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
    private Dictionary<string, ServerMetadata> ServerCatalog { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    private List<AlertEventEntity> RecentAlerts { get; set; } = [];
    private HashSet<string> AcknowledgedAlerts { get; } = new(StringComparer.OrdinalIgnoreCase);
    private List<MemberLoginAttemptEntity> RecentLoginFailures { get; set; } = [];
    private bool _settingsLoaded;
    private bool _uiPreferencesLoaded;
    private bool _pendingNetworkChartUpdate;
    private bool _pendingResourceChartUpdate;
    private bool IsChartLoading { get; set; }
    private ChartPanel SelectedChartPanel { get; set; } = ChartPanel.Network;
    private DashboardOverviewCounts _dashboardOverviewCounts;
    private readonly record struct DashboardOverviewCounts(
        int OnlineHosts,
        int OfflineHosts,
        int WarningHosts,
        int CriticalHosts,
        int ThresholdAlerts,
        int RecoveryAlerts,
        int AnomalyAlerts);
    private readonly List<string> _staleHistoryHostnames = [];

    private DashboardOverviewCounts GetDashboardOverviewCounts() => _dashboardOverviewCounts;

    private void RefreshDashboardOverviewCounts()
    {
        var onlineHosts = 0;
        var offlineHosts = 0;
        var warningHosts = 0;
        var criticalHosts = 0;
        foreach (var host in Hosts)
        {
            if (host.IsOnline)
                onlineHosts++;
            else
                offlineHosts++;

            if (IsWarning(host.Info))
                warningHosts++;
            if (IsCritical(host.Info))
                criticalHosts++;
        }

        var thresholdAlerts = 0;
        var recoveryAlerts = 0;
        var anomalyAlerts = 0;
        foreach (var alert in RecentAlerts)
        {
            switch (alert.Type)
            {
                case AlertType.Threshold:
                    thresholdAlerts++;
                    break;
                case AlertType.Recovery:
                    recoveryAlerts++;
                    break;
                case AlertType.Anomaly:
                    anomalyAlerts++;
                    break;
            }
        }

        _dashboardOverviewCounts = new DashboardOverviewCounts(
            onlineHosts,
            offlineHosts,
            warningHosts,
            criticalHosts,
            thresholdAlerts,
            recoveryAlerts,
            anomalyAlerts);
    }

    private HostState? SelectedHost => _hostsByName.GetValueOrDefault(CurrentHost);
    private IReadOnlyList<HostState> OrderedHosts => _orderedHosts;
    private IReadOnlyList<HostState> FilteredHosts => _orderedHosts
        .Where(MatchesHostFilter)
        .ToList();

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

    protected override async Task OnInitializedAsync()
    {
        MonitorState.Changed += OnStateChanged;
        await InitializeDashboardAsync();
        StartRefreshLoop();
    }

    private async Task InitializeDashboardAsync()
    {
        IsDashboardLoading = true;
        DashboardError = null;
        try
        {
            await LoadAlertSettings();
            await LoadRecentAlertsAsync();
            await LoadRecentLoginFailuresAsync();
            RefreshSnapshot();
        }
        catch
        {
            DashboardError = "Dashboard data could not be loaded.";
        }
        finally
        {
            IsDashboardLoading = false;
        }
    }

    private async Task RetryDashboardAsync()
    {
        await InitializeDashboardAsync();
        await InvokeAsync(StateHasChanged);
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            _alertDialogRef = DotNetObjectReference.Create(this);
            await JS.InvokeVoidAsync("accessibleDialog.bind", _alertDialog, _alertDialogRef, nameof(OnAlertDialogClosedAsync));
            _sqlDialogRef = DotNetObjectReference.Create(this);
            await JS.InvokeVoidAsync("accessibleDialog.bind", _sqlAccessDialog, _sqlDialogRef, nameof(OnSqlAccessDialogClosedAsync));
        }

        await JS.InvokeVoidAsync("accessibleDialog.sync", _alertDialog, ShowAlertPanel);
        await JS.InvokeVoidAsync("accessibleDialog.sync", _sqlAccessDialog, ShowSqlAccessPanel);

        if (!_settingsLoaded)
        {
            try
            {
                AutoRefresh = await JS.InvokeAsync<bool>("monitorSettings.get", "autoRefresh", true);
                _settingsLoaded = true;
                StateHasChanged();
            }
            catch
            {
                return;
            }
        }

        if (!_uiPreferencesLoaded)
        {
            try
            {
                var savedPanel = await JS.InvokeAsync<string>("monitorSettings.get", DashboardChartPanelSettingKey, SelectedChartPanel.ToString()) ?? SelectedChartPanel.ToString();
                var savedNetworkPreset = await JS.InvokeAsync<string>("monitorSettings.get", DashboardNetworkRangeSettingKey, NetworkRangePreset) ?? NetworkRangePreset;
                var savedResourcePreset = await JS.InvokeAsync<string>("monitorSettings.get", DashboardResourceRangeSettingKey, ResourceRangePreset) ?? ResourceRangePreset;

                if (Enum.TryParse(savedPanel, true, out ChartPanel chartPanel))
                {
                    SelectedChartPanel = chartPanel;
                }

                NetworkRangePreset = string.IsNullOrWhiteSpace(savedNetworkPreset) ? NetworkRangePreset : savedNetworkPreset;
                ResourceRangePreset = string.IsNullOrWhiteSpace(savedResourcePreset) ? ResourceRangePreset : savedResourcePreset;
                _uiPreferencesLoaded = true;

                await InvokeAsync(StateHasChanged);
                return;
            }
            catch
            {
                _uiPreferencesLoaded = true;
            }
        }

        if (CurrentHost == DashboardView || SelectedHost is null)
        {
            IsChartLoading = false;
            return;
        }

        if (SelectedDetailTab == DetailTab.SlowQueries)
        {
            IsChartLoading = false;
            return;
        }

        bool initialized;
        try
        {
            initialized = await JS.InvokeAsync<bool>("monitorCharts.init");
        }
        catch
        {
            return;
        }
        if (!initialized)
        {
            return;
        }

        // 각 차트별로 realtime 모드이거나 명시적 업데이트 요청 시 갱신
        var info = SelectedHost.Info;
        await JS.InvokeVoidAsync("monitorCharts.updateGauges", new
        {
            cpu = info.Dynamic.CpuInfo.Usage,
            memory = info.Dynamic.MemoryInfo.Usage,
            disk = info.Dynamic.DiskInfo.Percent
        });

        if (_pendingNetworkChartUpdate || NetworkRangePreset == "realtime")
        {
            _pendingNetworkChartUpdate = false;
            await PushNetworkChartAsync(SelectedHost.Info.Hostname);
        }
        if (_pendingResourceChartUpdate || ResourceRangePreset == "realtime")
        {
            _pendingResourceChartUpdate = false;
            await PushResourceChartAsync(SelectedHost.Info.Hostname);
        }

        IsChartLoading = false;
    }

    private void OnStateChanged()
    {
        InvokeAsync(() =>
        {
            RefreshSnapshot();
            StateHasChanged();
        });
    }

    private void StartRefreshLoop()
    {
        _timerCts = new CancellationTokenSource();
        _refreshTimer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        var timer = _refreshTimer;
        var timerToken = _timerCts.Token;
        _ = PeriodicTimerLoop.RunAsync(timer, RefreshDashboardTickAsync, timerToken);
    }

    private async Task RefreshDashboardTickAsync(CancellationToken cancellationToken)
    {
        if (!AutoRefresh)
        {
            return;
        }

        try
        {
            await InvokeAsync(async () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                RefreshSnapshot();
                StateHasChanged();

                // 각 차트별로 realtime 모드일 때만 자동 갱신
                if (CurrentHost != DashboardView && SelectedHost is not null
                    && SelectedDetailTab != DetailTab.SlowQueries)
                {
                    try
                    {
                        var initialized = await JS.InvokeAsync<bool>("monitorCharts.init", cancellationToken);
                        if (initialized)
                        {
                            if (NetworkRangePreset == "realtime")
                                await PushNetworkChartAsync(SelectedHost.Info.Hostname);
                            if (ResourceRangePreset == "realtime")
                                await PushResourceChartAsync(SelectedHost.Info.Hostname);
                        }
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        // Component shutdown can interrupt browser interop.
                    }
                    catch (JSException)
                    {
                        // Chart interop is optional while the page is refreshing.
                    }
                }
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Component shutdown ends the refresh tick normally.
        }
        catch (Exception exception)
        {
            Logger.LogWarning("Dashboard refresh tick failed ({ErrorType}).", exception.GetType().Name);
        }
    }

    private void RefreshSnapshot()
    {
        Hosts = MonitorState.GetSnapshot(_offlineThreshold).ToList();
        _hostsByName.Clear();
        foreach (var host in Hosts)
        {
            _hostsByName[host.Info.Hostname] = host;
        }

        DashboardHistoryCachePruner.PruneInactiveHosts(Histories, _hostsByName, _staleHistoryHostnames);
        DashboardHistoryCachePruner.PruneInactiveHosts(ChartHistories, _hostsByName, _staleHistoryHostnames);
        LastRefreshLocal = DateTime.Now;
        ServerCatalog = ServerCatalogRepository.LoadAll();
        _orderedHosts = Hosts
            .OrderBy(x => GetServerGroup(x.Info.Hostname), StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(GetHostSeverity)
            .ThenBy(x => x.Info.Hostname, StringComparer.OrdinalIgnoreCase)
            .ToList();
        RefreshDashboardOverviewCounts();
        if (_hostsByName.TryGetValue(CurrentHost, out var selectedHost))
        {
            if (!Histories.TryGetValue(selectedHost.Info.Hostname, out var liveHistory))
            {
                liveHistory = new HistorySeries();
                Histories[selectedHost.Info.Hostname] = liveHistory;
            }

            if (!ChartHistories.TryGetValue(selectedHost.Info.Hostname, out var chartHistory))
            {
                chartHistory = new HistorySeries();
                ChartHistories[selectedHost.Info.Hostname] = chartHistory;
            }

            var point = new HistoryPoint
            {
                TimestampUtc = DateTime.UtcNow,
                TimeLabel = DateTime.Now.ToString("MM-dd HH:mm"),
                Tx = selectedHost.Info.Dynamic.NetworkInfo.SentMbps,
                Rx = selectedHost.Info.Dynamic.NetworkInfo.RecvMbps,
                Cpu = selectedHost.Info.Dynamic.CpuInfo.Usage,
                Memory = selectedHost.Info.Dynamic.MemoryInfo.Usage,
                Disk = selectedHost.Info.Dynamic.DiskInfo.Percent
            };

            liveHistory.Points.Add(new HistoryPoint
            {
                TimestampUtc = point.TimestampUtc,
                TimeLabel = DateTime.Now.ToString("HH:mm:ss"),
                Tx = point.Tx,
                Rx = point.Rx,
                Cpu = point.Cpu,
                Memory = point.Memory,
                Disk = point.Disk
            });
            chartHistory.Points.Add(point);
            TrimLiveHistory(liveHistory);
            TrimHistory(chartHistory);
        }

        if (CurrentHost != DashboardView && !_hostsByName.ContainsKey(CurrentHost))
        {
            CurrentHost = DashboardView;
        }
    }

    private async Task PushChartDataAsync(string host)
    {
        if (!TryGetChartHistory(host, out var history))
        {
            return;
        }

        if (!_hostsByName.TryGetValue(host, out var hostState))
        {
            return;
        }

        var info = hostState.Info;

        var networkPoints = GetChartPoints(history, ChartKind.Network);
        var resourcePoints = GetChartPoints(history, ChartKind.Resource);

        NetworkHasData = networkPoints.Count > 0;
        ResourceHasData = resourcePoints.Count > 0;

        var networkPayloadPoints = networkPoints.Count > 0 ? networkPoints : history.Points.TakeLast(1).ToList();
        var resourcePayloadPoints = resourcePoints.Count > 0 ? resourcePoints : history.Points.TakeLast(1).ToList();
        await JS.InvokeVoidAsync("monitorCharts.update", new
        {
            cpu = info.Dynamic.CpuInfo.Usage,
            memory = info.Dynamic.MemoryInfo.Usage,
            disk = info.Dynamic.DiskInfo.Percent,
            networkLabels = networkPayloadPoints.Select(x => x.TimeLabel).ToList(),
            tx = networkPayloadPoints.Select(x => x.Tx).ToList(),
            rx = networkPayloadPoints.Select(x => x.Rx).ToList(),
            resourceLabels = resourcePayloadPoints.Select(x => x.TimeLabel).ToList(),
            cpuSeries = resourcePayloadPoints.Select(x => x.Cpu).ToList(),
            memorySeries = resourcePayloadPoints.Select(x => x.Memory).ToList()
        });
    }

    private async Task PushNetworkChartAsync(string host)
    {
        if (!TryGetChartHistory(host, out var history)) return;
        var points = GetChartPoints(history, ChartKind.Network);
        NetworkHasData = points.Count > 0;
        var payload = points.Count > 0 ? points : history.Points.TakeLast(1).ToList();
        await JS.InvokeVoidAsync("monitorCharts.updateNetwork", new
        {
            labels = payload.Select(x => x.TimeLabel).ToList(),
            tx = payload.Select(x => x.Tx).ToList(),
            rx = payload.Select(x => x.Rx).ToList()
        });
    }

    private async Task PushResourceChartAsync(string host)
    {
        if (!TryGetChartHistory(host, out var history)) return;
        var points = GetChartPoints(history, ChartKind.Resource);
        ResourceHasData = points.Count > 0;
        var payload = points.Count > 0 ? points : history.Points.TakeLast(1).ToList();
        await JS.InvokeVoidAsync("monitorCharts.updateResource", new
        {
            labels = payload.Select(x => x.TimeLabel).ToList(),
            cpuSeries = payload.Select(x => x.Cpu).ToList(),
            memorySeries = payload.Select(x => x.Memory).ToList()
        });
    }

    private async Task PushChartIfReadyAsync(string host)
    {
        try
        {
            var initialized = await JS.InvokeAsync<bool>("monitorCharts.init");
            if (initialized)
            {
                await PushChartDataAsync(host);
            }
        }
        catch { }
    }

    private static double ToGb(long bytes) => bytes / 1024d / 1024d / 1024d;

    private void ShowDashboard()
    {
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
        SqlTargetStatusMessage = $"Loaded SQL access for {host}.";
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

    private string GetRangeDisplay(DateTime? startLocal, DateTime? endLocal)
    {
        if (startLocal is null || endLocal is null)
        {
            return Language.T("실시간", "Real time");
        }

        var culture = CultureInfo.GetCultureInfo("ko-KR");
        return $"{startLocal.Value.ToString("yyyy. MM. dd. tt h:mm:ss", culture)} - {endLocal.Value.ToString("yyyy. MM. dd. tt h:mm:ss", culture)}";
    }

    private string GetSelectedChartTitle()
    {
        return SelectedChartPanel == ChartPanel.Network
            ? Language.T("네트워크 트래픽", "Network traffic")
            : Language.T("리소스 사용량", "Resource usage");
    }

    private string GetSelectedChartSummary()
    {
        if (SelectedHost is null)
        {
            return Language.T("차트 상세 정보를 보려면 호스트를 선택하세요.", "Select a host to view chart details.");
        }

        var info = SelectedHost.Info;
        return SelectedChartPanel == ChartPanel.Network
            ? $"TX {info.Dynamic.NetworkInfo.SentMbps.ToString("0.000", CultureInfo.InvariantCulture)} Mbps · RX {info.Dynamic.NetworkInfo.RecvMbps.ToString("0.000", CultureInfo.InvariantCulture)} Mbps"
            : $"CPU {info.Dynamic.CpuInfo.Usage.ToString("0.0", CultureInfo.InvariantCulture)}% · {Language.T("메모리", "Memory")} {info.Dynamic.MemoryInfo.Usage.ToString("0.0", CultureInfo.InvariantCulture)}% · {Language.T("디스크", "Disk")} {info.Dynamic.DiskInfo.Percent.ToString("0.0", CultureInfo.InvariantCulture)}%";
    }

    private string GetSelectedChartSummaryText()
    {
        if (SelectedHost is null)
        {
            return Language.T("차트 상세 정보를 보려면 호스트를 선택하세요.", "Select a host to view chart details.");
        }

        var info = SelectedHost.Info;
        return SelectedChartPanel == ChartPanel.Network
            ? $"TX {info.Dynamic.NetworkInfo.SentMbps.ToString("0.000", CultureInfo.InvariantCulture)} Mbps · RX {info.Dynamic.NetworkInfo.RecvMbps.ToString("0.000", CultureInfo.InvariantCulture)} Mbps"
            : $"CPU {info.Dynamic.CpuInfo.Usage.ToString("0.0", CultureInfo.InvariantCulture)}% · {Language.T("메모리", "Memory")} {info.Dynamic.MemoryInfo.Usage.ToString("0.0", CultureInfo.InvariantCulture)}% · {Language.T("디스크", "Disk")} {info.Dynamic.DiskInfo.Percent.ToString("0.0", CultureInfo.InvariantCulture)}%";
    }

    private async Task LoadHistoryAsync(string host, int? windowMinutesOverride = null)
    {
        var windowMinutes = windowMinutesOverride ?? Configuration.GetValue<int?>("Monitoring:History:WindowMinutes") ?? DefaultHistoryWindowMinutes;
        if (windowMinutes <= 0)
        {
            windowMinutes = DefaultHistoryWindowMinutes;
        }

        try
        {
            var url = $"api/monitor/history?hostname={Uri.EscapeDataString(host)}&minutes={windowMinutes}";
            var response = await GetJsonFromBrowserAsync<HistoryResponse>(url);
            if (response?.Data is null)
            {
                return;
            }

            var history = new HistorySeries();
            foreach (var row in response.Data)
            {
                history.Points.Add(new HistoryPoint
                {
                    TimestampUtc = row.CreatedUtc,
                    TimeLabel = row.CreatedUtc.ToLocalTime().ToString("MM-dd HH:mm"),
                    Tx = row.SentMbps,
                    Rx = row.RecvMbps,
                    Cpu = row.CpuUsage,
                    Memory = row.MemoryUsage,
                    Disk = row.DiskUsage
                });
            }

            ChartHistories[host] = history;
            _currentHistoryWindowMinutes = windowMinutes;
        }
        catch
        {
            // ignore history load failures
        }
    }

    private void TrimHistory(HistorySeries history)
    {
        // 현재 선택된 범위 중 가장 넓은 것을 기준으로 trim
        var configMinutes = Configuration.GetValue<int?>("Monitoring:History:WindowMinutes") ?? DefaultHistoryWindowMinutes;
        if (configMinutes <= 0) configMinutes = DefaultHistoryWindowMinutes;

        var windowMinutes = Math.Max(configMinutes, _currentHistoryWindowMinutes);

        var cutoff = DateTime.UtcNow.AddMinutes(-windowMinutes);
        while (history.Points.Count > 0 && history.Points[0].TimestampUtc < cutoff)
        {
            history.Points.RemoveAt(0);
        }
    }

    private bool TryGetChartHistory(string host, out HistorySeries history)
    {
        if (ChartHistories.TryGetValue(host, out var chartHistory) && chartHistory is not null)
        {
            history = chartHistory;
            return true;
        }

        history = new HistorySeries();
        return false;
    }

    private static void TrimLiveHistory(HistorySeries history)
    {
        const int maxLivePoints = 60;
        while (history.Points.Count > maxLivePoints)
        {
            history.Points.RemoveAt(0);
        }
    }

    private List<HistoryPoint> GetChartPoints(HistorySeries history, ChartKind kind)
    {
        var startLocal = kind == ChartKind.Network ? NetworkRangeStartLocal : ResourceRangeStartLocal;
        var endLocal = kind == ChartKind.Network ? NetworkRangeEndLocal : ResourceRangeEndLocal;

        if (startLocal is not null && endLocal is not null)
        {
            var startUtc = DateTime.SpecifyKind(startLocal.Value, DateTimeKind.Local).ToUniversalTime();
            var endUtc = DateTime.SpecifyKind(endLocal.Value, DateTimeKind.Local).ToUniversalTime();
            return history.Points
                .Where(x => x.TimestampUtc >= startUtc && x.TimestampUtc <= endUtc)
                .ToList();
        }

        // realtime: show last ChartWindowPoints
        return history.Points.TakeLast(ChartWindowPoints).ToList();
    }

    private async Task EnsureHistoryWindowForRangeAsync(string host, DateTime startLocal)
    {
        var startUtc = DateTime.SpecifyKind(startLocal, DateTimeKind.Local).ToUniversalTime();
        var minutesNeeded = (int)Math.Ceiling((DateTime.UtcNow - startUtc).TotalMinutes);
        if (minutesNeeded <= 0) return;

        if (minutesNeeded > _currentHistoryWindowMinutes)
        {
            await LoadHistoryAsync(host, minutesNeeded);
        }
        else
        {
            // 더 좁은 범위로 전환 시에도 _currentHistoryWindowMinutes 갱신
            // (TrimHistory가 필요 이상으로 데이터를 유지하지 않도록)
            _currentHistoryWindowMinutes = minutesNeeded;
        }
    }

    private void SetDetailTab(DetailTab tab)
    {
        SelectedDetailTab = tab;
        _ = InvokeAsync(StateHasChanged);
        if (tab == DetailTab.SlowQueries)
        {
            _ = LoadSlowQueries();
            _ = LoadBlockingQueries();
            _ = LoadTopIoQueries();
        }
    }

    private async Task LoadAlertSettings()
    {
        var baseSettings = Configuration.GetSection("Monitoring:Alerts").Get<AlertSettings>() ?? new AlertSettings();
        AlertSettings = AlertSettingsRepository.Load(baseSettings);
    }

    private async Task SaveAlertSettings()
    {
        try
        {
            AlertSettingsRepository.Save(AlertSettings);
            await AuditLogService.WriteAsync(
                "alert_settings_update",
                null,
                true,
                "Alert settings updated from the dashboard.",
                CancellationToken.None);
            await JS.InvokeVoidAsync("monitorSettings.showToast", Language.T("알림 규칙을 저장했습니다.", "Alert rules saved."), "success");
        }
        catch
        {
            await JS.InvokeVoidAsync("monitorSettings.showToast", Language.T("알림 규칙 저장에 실패했습니다.", "Alert rules could not be saved."), "danger");
        }
    }

    private async Task LoadRecentAlertsAsync()
    {
        try
        {
            await using var db = await DbFactory.CreateDbContextAsync();
            RecentAlerts = await db.AlertEvents
                .OrderByDescending(x => x.TimestampUtc)
                .Take(5)
                .ToListAsync();
        }
        catch
        {
            RecentAlerts = [];
        }
        finally
        {
            RefreshDashboardOverviewCounts();
            await InvokeAsync(StateHasChanged);
        }
    }

    private async Task LoadRecentLoginFailuresAsync()
    {
        try
        {
            await using var db = await DbFactory.CreateDbContextAsync();
            RecentLoginFailures = await db.MemberLoginAttempts
                .Where(x => !x.Success)
                .OrderByDescending(x => x.CreatedUtc)
                .Take(5)
                .ToListAsync();
        }
        catch
        {
            RecentLoginFailures = [];
        }
        finally
        {
            await InvokeAsync(StateHasChanged);
        }
    }

    private Task LoadSqlTargetSettingsAsync()
    {
        if (SelectedHost is null)
        {
            SqlTargetStatusMessage = "Select a host first.";
            return Task.CompletedTask;
        }

        SqlTargetSettings = SlowQueryService.GetSqlTargetSettings(SelectedHost.Info.Hostname);
        SqlTargetStatusMessage = $"Loaded SQL access for {SelectedHost.Info.Hostname}.";
        return InvokeAsync(StateHasChanged);
    }

    private async Task SaveSqlTargetSettingsAsync()
    {
        if (SelectedHost is null)
        {
            SqlTargetStatusMessage = "Select a host first.";
            return;
        }

        if (string.IsNullOrWhiteSpace(SqlTargetSettings.Server))
        {
            SqlTargetStatusMessage = "SQL Server host is required.";
            return;
        }

        IsSavingSqlTarget = true;
        try
        {
            SlowQueryService.SaveSqlTargetSettings(SelectedHost.Info.Hostname, SqlTargetSettings);
            SqlTargetStatusMessage = $"Saved SQL access for {SelectedHost.Info.Hostname}.";
            await JS.InvokeVoidAsync("monitorSettings.showToast", Language.T("SQL 접근 설정을 저장했습니다.", "SQL access settings saved."), "success");
        }
        catch
        {
            SqlTargetStatusMessage = "SQL access settings could not be saved.";
            await JS.InvokeVoidAsync("monitorSettings.showToast", Language.T("SQL 접근 설정 저장에 실패했습니다.", "SQL access settings could not be saved."), "danger");
        }
        finally
        {
            IsSavingSqlTarget = false;
            await InvokeAsync(StateHasChanged);
        }
    }

    private async Task ResetSqlTargetSettingsAsync()
    {
        if (SelectedHost is null)
        {
            SqlTargetStatusMessage = "Select a host first.";
            return;
        }

        SlowQueryService.RemoveSqlTargetSettings(SelectedHost.Info.Hostname);
        SqlTargetSettings = SlowQueryService.GetSqlTargetSettings(SelectedHost.Info.Hostname);
        SqlTargetStatusMessage = $"Reset SQL access for {SelectedHost.Info.Hostname} to the default configuration.";
        await InvokeAsync(StateHasChanged);
    }

    private async Task LoadSlowQueries()
    {
        if (SelectedHost is null)
        {
            return;
        }

        IsLoadingSlowQueries = true;
        SlowQueryError = null;
        try
        {
            var host = SelectedHost.Info.Hostname;
            var result = await FetchListAsync<SlowQueryRow>($"api/sql/slow-queries?hostname={Uri.EscapeDataString(host)}");
            if (result.Error is not null)
            {
                SlowQueryError = result.Error;
                SlowQueries = [];
            }
            else
            {
                SlowQueries = result.Data ?? [];
            }
        }
        finally
        {
            IsLoadingSlowQueries = false;
        }
    }

    private async Task LoadBlockingQueries()
    {
        if (SelectedHost is null)
        {
            return;
        }

        IsLoadingBlockingQueries = true;
        BlockingQueryError = null;
        try
        {
            var host = SelectedHost.Info.Hostname;
            var result = await FetchListAsync<BlockingQueryRow>($"api/sql/blocking-queries?hostname={Uri.EscapeDataString(host)}");
            if (result.Error is not null)
            {
                BlockingQueryError = result.Error;
                BlockingQueries = [];
            }
            else
            {
                BlockingQueries = result.Data ?? [];
            }
        }
        finally
        {
            IsLoadingBlockingQueries = false;
        }
    }

    private async Task LoadTopIoQueries()
    {
        if (SelectedHost is null)
        {
            return;
        }

        IsLoadingTopIoQueries = true;
        TopIoError = null;
        try
        {
            var host = SelectedHost.Info.Hostname;
            var result = await FetchListAsync<TopIoQueryRow>($"api/sql/top-io-queries?hostname={Uri.EscapeDataString(host)}");
            if (result.Error is not null)
            {
                TopIoError = result.Error;
                TopIoQueries = [];
            }
            else
            {
                TopIoQueries = result.Data ?? [];
            }
        }
        finally
        {
            IsLoadingTopIoQueries = false;
        }
    }

    private async Task<(List<T>? Data, string? Error)> FetchListAsync<T>(string url)
    {
        try
        {
            var response = await JS.InvokeAsync<BrowserApiResponse>("monitorSettings.getJson", url);
            if (!response.Ok)
            {
                Logger.LogWarning("Dashboard data request returned HTTP {StatusCode}.", response.Status);
                return (null, PageOperationFeedback.For(PageOperation.DashboardDataLoad, Language));
            }

            var data = string.IsNullOrWhiteSpace(response.Body)
                ? null
                : JsonSerializer.Deserialize<List<T>>(response.Body, JsonSerializerOptions.Web);
            return (data ?? [], null);
        }
        catch (Exception ex)
        {
            Logger.LogWarning("Dashboard data request failed ({ErrorType}).", ex.GetType().Name);
            return (null, PageOperationFeedback.For(PageOperation.DashboardDataLoad, Language));
        }
    }

    private async Task<T?> GetJsonFromBrowserAsync<T>(string url)
    {
        var response = await JS.InvokeAsync<BrowserApiResponse>("monitorSettings.getJson", url);
        if (!response.Ok)
        {
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(response.Body)
                ? $"Request failed: {response.Status}"
                : response.Body);
        }

        return string.IsNullOrWhiteSpace(response.Body)
            ? default
            : JsonSerializer.Deserialize<T>(response.Body, JsonSerializerOptions.Web);
    }

    private static bool IsWarning(MonitoringInfo info)
    {
        return info.Dynamic.CpuInfo.Usage >= 60 || info.Dynamic.MemoryInfo.Usage >= 75 || info.Dynamic.DiskInfo.Percent >= 85;
    }

    private static bool IsCritical(MonitoringInfo info)
    {
        return info.Dynamic.CpuInfo.Usage >= 85 || info.Dynamic.MemoryInfo.Usage >= 90 || info.Dynamic.DiskInfo.Percent >= 95;
    }

    private bool IsAlertAcknowledged(AlertEventEntity alert) =>
        AcknowledgedAlerts.Contains(BuildAlertKey(alert.Hostname, alert.Metric));

    private async Task AcknowledgeAlert(AlertEventEntity alert)
    {
        await AlertSuppressor.SetPersistedAsync(
            alert.Hostname,
            alert.Metric,
            DateTime.UtcNow.AddHours(24),
            "Acknowledged from dashboard",
            "ack");
        AcknowledgedAlerts.Add(BuildAlertKey(alert.Hostname, alert.Metric));
    }

    private static string BuildAlertKey(string hostname, string metric) => $"{hostname}::{metric}";

    private async Task ManualRefreshAsync()
    {
        RefreshSnapshot();
        await LoadRecentAlertsAsync();
        await LoadRecentLoginFailuresAsync();
        StateHasChanged();
    }

    private static int GetHostSeverity(HostState host)
    {
        if (!host.IsOnline)
        {
            return 3;
        }

        if (IsCritical(host.Info))
        {
            return 2;
        }

        if (IsWarning(host.Info))
        {
            return 1;
        }

        return 0;
    }

    private string GetServerGroup(string hostname)
    {
        return ServerCatalog.TryGetValue(hostname, out var metadata) ? metadata.Group : string.Empty;
    }

    private IReadOnlyList<string> GetServerTags(string hostname)
    {
        if (!ServerCatalog.TryGetValue(hostname, out var metadata) || string.IsNullOrWhiteSpace(metadata.Tags))
        {
            return Array.Empty<string>();
        }

        return metadata.Tags
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(tag => !string.IsNullOrWhiteSpace(tag))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(5)
            .ToList();
    }

    public void Dispose()
    {
        MonitorState.Changed -= OnStateChanged;
        _timerCts?.Cancel();
        _refreshTimer?.Dispose();
        _timerCts?.Dispose();
        _alertDialogRef?.Dispose();
        _sqlDialogRef?.Dispose();
    }

    private sealed class HistorySeries
    {
        public List<HistoryPoint> Points { get; } = [];
    }

    private sealed class HistoryPoint
    {
        public DateTime TimestampUtc { get; set; }
        public string TimeLabel { get; set; } = string.Empty;
        public double Tx { get; set; }
        public double Rx { get; set; }
        public double Cpu { get; set; }
        public double Memory { get; set; }
        public double Disk { get; set; }
    }

    private sealed class HistoryResponse
    {
        public string Hostname { get; set; } = string.Empty;
        public int WindowMinutes { get; set; }
        public List<HistoryRow> Data { get; set; } = [];
    }

    private sealed record BrowserApiResponse(bool Ok, int Status, string? Body);

    private sealed class HistoryRow
    {
        public DateTime CreatedUtc { get; set; }
        public double CpuUsage { get; set; }
        public double MemoryUsage { get; set; }
        public double DiskUsage { get; set; }
        public double SentMbps { get; set; }
        public double RecvMbps { get; set; }
        public int? Status { get; set; }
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

    private enum ChartKind
    {
        Network,
        Resource
    }

    private sealed class OllamaAnalysisEntry
    {
        public DateTime TimestampUtc { get; set; }
        public string Source { get; set; } = string.Empty;
        public double Status5xxRatio { get; set; }
        public string Response { get; set; } = string.Empty;
    }
}
