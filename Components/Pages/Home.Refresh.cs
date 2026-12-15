using Microsoft.JSInterop;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class Home
{
    private readonly TimeSpan _offlineThreshold = TimeSpan.FromSeconds(15);
    private PeriodicTimer? _refreshTimer;
    private Task? _refreshLoopTask;
    private CancellationTokenSource? _timerCts;
    private readonly CancellationTokenSource _stateChangeRefreshCts = new();
    private int _stateChangeRefreshPending;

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
}
