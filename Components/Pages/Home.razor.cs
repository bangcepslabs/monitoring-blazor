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
    private const string DashboardNetworkRangeSettingKey = "dashboard.networkRangePreset";
    private const string DashboardResourceRangeSettingKey = "dashboard.resourceRangePreset";
    private const int DefaultHistoryWindowMinutes = 180;
    private const int ChartWindowPoints = 120;
    private readonly TimeSpan _offlineThreshold = TimeSpan.FromSeconds(15);
    private PeriodicTimer? _refreshTimer;
    private Task? _refreshLoopTask;
    private CancellationTokenSource? _timerCts;
    private readonly CancellationTokenSource _stateChangeRefreshCts = new();
    private int _stateChangeRefreshPending;
    private bool _chartResourcesInitialized;
    private IJSObjectReference? _monitorChartsModule;
    private IJSObjectReference? _accessibleDialogModule;
    private IJSObjectReference? _chartLoaderModule;
    private IReadOnlyList<HostState> Hosts { get; set; } = Array.Empty<HostState>();
    private List<HostState> _orderedHosts = [];
    private readonly Dictionary<string, HostState> _hostsByName = new(StringComparer.OrdinalIgnoreCase);
    private string HostSearch { get; set; } = string.Empty;
    private string HostFilter { get; set; } = "all";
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
    private string SqlHostSearch { get; set; } = string.Empty;
    private int _sqlHostPage = 1;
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
    private int _currentHostPage = 1;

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

    private int CountSqlFilteredHosts()
    {
        var search = SqlHostSearch.Trim();
        return string.IsNullOrEmpty(search)
            ? _orderedHosts.Count
            : _orderedHosts.Count(host => MatchesSqlHostSearch(host, search));
    }

    private List<HostState> GetSqlFilteredHostPage(int page)
    {
        var search = SqlHostSearch.Trim();
        var hosts = string.IsNullOrEmpty(search)
            ? _orderedHosts
            : _orderedHosts.Where(host => MatchesSqlHostSearch(host, search));
        return hosts
            .Skip((page - 1) * DashboardHostPagination.PageSize)
            .Take(DashboardHostPagination.PageSize)
            .ToList();
    }

    private void ResetSqlHostPage() => _sqlHostPage = 1;

    private void SetSqlHostPage(int page)
    {
        var filteredHostCount = CountSqlFilteredHosts();
        _sqlHostPage = DashboardHostPagination.NormalizePage(page, filteredHostCount);
    }

    private static bool MatchesSqlHostSearch(HostState host, string search) =>
        host.Info.Hostname.Contains(search, StringComparison.OrdinalIgnoreCase)
        || host.Info.Ip.Contains(search, StringComparison.OrdinalIgnoreCase);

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
            LoadAlertSettings();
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
            _accessibleDialogModule = await JS.InvokeAsync<IJSObjectReference>("import", "./js/accessible-dialog.js");
            _chartLoaderModule = await JS.InvokeAsync<IJSObjectReference>("import", "./js/chart-loader.js");
            _monitorChartsModule = await JS.InvokeAsync<IJSObjectReference>("import", "./js/monitoring-charts.js");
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
            if (_chartResourcesInitialized)
            {
                try
                {
                    await JS.InvokeVoidAsync("monitorCharts.dispose");
                }
                catch (JSDisconnectedException)
                {
                }

                _chartResourcesInitialized = false;
            }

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
        _chartResourcesInitialized = true;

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
        if (!AutoRefresh || _isDisposed || Interlocked.Exchange(ref _stateChangeRefreshPending, 1) != 0)
        {
            return;
        }

        _ = RefreshAfterStateChangeAsync();
    }

    private async Task RefreshAfterStateChangeAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(250), _stateChangeRefreshCts.Token);
            await InvokeAsync(() =>
            {
                if (_isDisposed || !AutoRefresh)
                {
                    return;
                }

                RefreshSnapshot();
                StateHasChanged();
            });
        }
        catch (OperationCanceledException) when (_stateChangeRefreshCts.IsCancellationRequested)
        {
            // Component disposal cancels a queued state refresh.
        }
        catch (Exception exception)
        {
            Logger.LogWarning("Dashboard state refresh failed ({ErrorType}).", exception.GetType().Name);
        }
        finally
        {
            Volatile.Write(ref _stateChangeRefreshPending, 0);
        }
    }

    private void StartRefreshLoop()
    {
        _timerCts = new CancellationTokenSource();
        _refreshTimer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        var timer = _refreshTimer;
        var timerToken = _timerCts.Token;
        _refreshLoopTask = PeriodicTimerLoop.RunAsync(timer, RefreshDashboardTickAsync, timerToken);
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
                            _chartResourcesInitialized = true;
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
        Hosts = MonitorState.GetSnapshotForCustomOrdering(_offlineThreshold);
        _hostsByName.Clear();
        foreach (var host in Hosts)
        {
            _hostsByName[host.Info.Hostname] = host;
        }

        DashboardHistoryCachePruner.PruneInactiveHosts(Histories, _hostsByName, _staleHistoryHostnames);
        DashboardHistoryCachePruner.PruneInactiveHosts(ChartHistories, _hostsByName, _staleHistoryHostnames);
        LastRefreshLocal = DateTime.Now;
        ServerCatalog = ServerCatalogRepository.LoadSnapshot();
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
            InvalidateSqlDiagnostics();
            CurrentHost = DashboardView;
        }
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

    private void InvalidateSqlDiagnostics()
    {
        Interlocked.Increment(ref _slowQueryRequestVersion);
        Interlocked.Increment(ref _blockingQueryRequestVersion);
        Interlocked.Increment(ref _topIoQueryRequestVersion);
        AbortBrowserRequest(_slowQueryRequestId);
        AbortBrowserRequest(_blockingQueryRequestId);
        AbortBrowserRequest(_topIoQueryRequestId);
        _slowQueryRequestId = null;
        _blockingQueryRequestId = null;
        _topIoQueryRequestId = null;
        IsLoadingSlowQueries = false;
        IsLoadingBlockingQueries = false;
        IsLoadingTopIoQueries = false;
        SlowQueries = null;
        BlockingQueries = null;
        TopIoQueries = null;
        SlowQueryError = null;
        BlockingQueryError = null;
        TopIoError = null;
    }

    private void AbortBrowserRequest(string? requestId)
    {
        if (!string.IsNullOrWhiteSpace(requestId))
        {
            _ = AbortBrowserRequestAsync(requestId);
        }
    }

    private async Task AbortBrowserRequestAsync(string requestId)
    {
        try
        {
            await JS.InvokeVoidAsync("monitorSettings.abortRequest", requestId);
        }
        catch (JSException)
        {
            // Request cancellation is best-effort during page teardown.
        }
        catch (InvalidOperationException)
        {
            // JS interop may already be unavailable during page teardown.
        }
        catch (OperationCanceledException)
        {
            // Circuit shutdown can cancel the best-effort abort notification.
        }
    }

    private bool IsSelectedSqlHost(string hostname) =>
        string.Equals(SelectedHost?.Info.Hostname, hostname, StringComparison.OrdinalIgnoreCase);

    private async Task RefreshSqlDiagnosticsUiAsync()
    {
        if (_isDisposed)
        {
            return;
        }

        try
        {
            await InvokeAsync(StateHasChanged);
        }
        catch (InvalidOperationException)
        {
            // Component disposal can race a finishing browser request.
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
