using Microsoft.JSInterop;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Components.Pages;

public partial class Home
{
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
}
