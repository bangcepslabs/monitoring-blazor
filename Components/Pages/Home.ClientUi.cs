using Microsoft.JSInterop;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components;

namespace Monitoring.Blazor.Components.Pages;

public partial class Home
{
    private const string DashboardNetworkRangeSettingKey = "dashboard.networkRangePreset";
    private const string DashboardResourceRangeSettingKey = "dashboard.resourceRangePreset";
    private bool _chartResourcesInitialized;
    private IJSObjectReference? _monitorChartsModule;
    private IJSObjectReference? _accessibleDialogModule;
    private IJSObjectReference? _chartLoaderModule;
    private bool _settingsLoaded;
    private bool _uiPreferencesLoaded;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            _accessibleDialogModule = await JS.InvokeAsync<IJSObjectReference>("import", "./js/accessible-dialog.js");
            _chartLoaderModule = await JS.InvokeAsync<IJSObjectReference>("import", "./js/chart-loader.js");
            _monitorChartsModule = await JS.InvokeAsync<IJSObjectReference>("import", "./js/monitoring-charts.js");
            _alertDialogRef = DotNetObjectReference.Create(this);
            await _accessibleDialogModule.InvokeVoidAsync("bind", _alertDialog, _alertDialogRef, nameof(OnAlertDialogClosedAsync));
            _sqlDialogRef = DotNetObjectReference.Create(this);
            await _accessibleDialogModule.InvokeVoidAsync("bind", _sqlAccessDialog, _sqlDialogRef, nameof(OnSqlAccessDialogClosedAsync));
        }

        if (_accessibleDialogModule is not null)
        {
            await _accessibleDialogModule.InvokeVoidAsync("sync", _alertDialog, ShowAlertPanel);
            await _accessibleDialogModule.InvokeVoidAsync("sync", _sqlAccessDialog, ShowSqlAccessPanel);
        }

        if (_restoreManageMenuFocus)
        {
            _restoreManageMenuFocus = false;
            await _manageMenuToggle.FocusAsync();
        }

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

        if (CurrentHost == DashboardView || SelectedHost is null || SelectedDetailTab == DetailTab.SlowQueries)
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
}
