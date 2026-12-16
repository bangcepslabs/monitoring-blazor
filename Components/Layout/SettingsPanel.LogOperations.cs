using System.Text.Json;
using Microsoft.JSInterop;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Layout;

public partial class SettingsPanel
{
    private static readonly JsonSerializerOptions IisReportJsonOptions = new() { WriteIndented = true };

    private async Task LoadLatestIisReportAsync()
    {
        try
        {
            var latest = await ReadJsonAsync<OllamaAnalysisEntry>("api/ollama/latest");
            _iisReportEntry = latest;
            _iisReportSummary = latest?.Response ?? string.Empty;
            _iisReportRawJson = null;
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
        var json = GetIisReportJson();
        if (json is null)
        {
            SetStatusMessage(Language.T("내려받을 IIS 보고서가 없습니다.", "No IIS report is available to download."));
            await InvokeAsync(StateHasChanged);
            return;
        }

        var fileName = $"iis-report-{DateTime.Now:yyyyMMdd-HHmmss}.json";
        await JS.InvokeVoidAsync("monitorSettings.downloadText", fileName, json, "application/json");
        if (!ShowIisReportJson)
        {
            _iisReportRawJson = null;
        }
        SetStatusMessage(Language.T($"다운로드를 시작했습니다: {fileName}", $"Download started: {fileName}."));
        await InvokeAsync(StateHasChanged);
    }

    private Task ToggleIisReportJsonView()
    {
        if (ShowIisReportJson)
        {
            ShowIisReportJson = false;
            _iisReportRawJson = null;
        }
        else if (GetIisReportJson() is not null)
        {
            ShowIisReportJson = true;
        }

        return InvokeAsync(StateHasChanged);
    }

    private string? GetIisReportJson()
    {
        if (_iisReportEntry is null)
        {
            return null;
        }

        return _iisReportRawJson ??= JsonSerializer.Serialize(_iisReportEntry, IisReportJsonOptions);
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
