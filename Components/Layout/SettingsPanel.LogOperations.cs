using System.Text.Json;
using Microsoft.JSInterop;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Layout;

public partial class SettingsPanel
{
    private async Task LoadLatestIisReportAsync()
    {
        try
        {
            var latest = await ReadJsonAsync<OllamaAnalysisEntry>("api/ollama/latest");
            _iisReportSummary = latest?.Response ?? string.Empty;
            _iisReportRawJson = latest is null
                ? string.Empty
                : JsonSerializer.Serialize(latest, new JsonSerializerOptions { WriteIndented = true });
            ShowIisReportJson = false;
            SetStatusMessage(latest is null
                ? Language.T("저장된 IIS 분석 결과가 없습니다.", "No IIS analysis found.")
                : Language.T("최근 IIS 분석 결과를 불러왔습니다.", "Latest IIS analysis loaded."));
        }
        catch (Exception ex)
        {
            SetStatusFailure(ex, SettingsPanelOperation.LoadReport);
        }

        await InvokeAsync(StateHasChanged);
    }

    private async Task DownloadIisReportAsync()
    {
        if (string.IsNullOrWhiteSpace(_iisReportRawJson))
        {
            SetStatusMessage(Language.T("내려받을 IIS 보고서가 없습니다.", "No IIS report is available to download."));
            await InvokeAsync(StateHasChanged);
            return;
        }

        var fileName = $"iis-report-{DateTime.Now:yyyyMMdd-HHmmss}.json";
        await JS.InvokeVoidAsync("monitorSettings.downloadText", fileName, _iisReportRawJson, "application/json");
        SetStatusMessage(Language.T($"다운로드를 시작했습니다: {fileName}", $"Download started: {fileName}."));
        await InvokeAsync(StateHasChanged);
    }

    private Task ToggleIisReportJsonView()
    {
        ShowIisReportJson = !ShowIisReportJson;
        return InvokeAsync(StateHasChanged);
    }

    private async Task RunLogExportNowAsync()
    {
        try
        {
            await SaveJsonAsync("api/log-export/run", new { });
            SetStatusMessage(Language.T("로그 내보내기를 완료했습니다.", "Log export completed."));
        }
        catch (Exception ex)
        {
            SetStatusFailure(ex, SettingsPanelOperation.LogExport);
        }

        await InvokeAsync(StateHasChanged);
    }
}
