using System.Globalization;
using System.Text.Json;
using Microsoft.JSInterop;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class Home
{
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

    private enum ChartKind
    {
        Network,
        Resource
    }
}
