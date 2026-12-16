using Microsoft.JSInterop;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Components.Pages;

public partial class Home
{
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
            SqlTargetSettings = SqlTargetSettingsService.GetSettings(host);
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
}
