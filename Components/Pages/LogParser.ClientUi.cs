using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class LogParser
{
    private ElementReference _questionTemplateDialog;
    private object? _renderedTopIpChartSource;
    private string? _renderedTopIpChartCanvasId;
    private DotNetObjectReference<LogParser>? _settingsRef;
    private readonly List<IJSObjectReference> _browserModules = [];
    private IJSObjectReference? _accessibleDialogModule;
    private bool _browserModulesLoaded;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            try
            {
                _accessibleDialogModule = await JS.InvokeAsync<IJSObjectReference>("import", "./js/accessible-dialog.js");
                _browserModules.Add(_accessibleDialogModule);
                foreach (var modulePath in new[]
                {
                    "./js/log-parser-columns.js",
                    "./js/export.js",
                    "./js/chart-loader.js",
                    "./js/log-parser-analysis.js",
                    "./js/ollama-stream.js"
                })
                {
                    _browserModules.Add(await JS.InvokeAsync<IJSObjectReference>("import", modulePath));
                }
                _browserModulesLoaded = true;

                _settingsRef = DotNetObjectReference.Create(this);
                await _accessibleDialogModule.InvokeVoidAsync("bind", _questionTemplateDialog, _settingsRef);
                UseOllama = await JS.InvokeAsync<bool>("monitorSettings.get", "ollamaEnabled", true);
                IsAnalysisReportCollapsed = await JS.InvokeAsync<bool>("monitorSettings.get", "logParser.analysisCollapsed", false);
                IsRecentReportsCollapsed = await JS.InvokeAsync<bool>("monitorSettings.get", "logParser.recentReportsCollapsed", false);
                await JS.InvokeVoidAsync("monitorSettings.watch", "ollamaEnabled", _settingsRef, nameof(OnOllamaPreferenceChanged));
                await LoadRuntimeAnalysisSettingsAsync();
                await LoadRecentAnalysisHistoryAsync();
                await JS.InvokeVoidAsync("logParserColumns.init", "#log-entries-grid", "logParser.columns");
                await InvokeAsync(StateHasChanged);
            }
            catch (Exception exception)
            {
                Logger.LogWarning("Log parser browser initialization failed ({ErrorType}).", exception.GetType().Name);
                UseOllama = true;
            }
        }

        if (_browserModulesLoaded && _accessibleDialogModule is not null)
        {
            await _accessibleDialogModule.InvokeVoidAsync("sync", _questionTemplateDialog, IsQuestionTemplateDialogOpen);
        }

        var topIpSource = IsWorkspaceMode ? (object?)WorkspaceSummary?.TopIps : CachedTopIpAccess;
        var hasTopIps = IsWorkspaceMode ? WorkspaceSummary?.TopIps.Count is > 0 : CachedTopIpAccess.Count > 0;
        if (IsAnalysisReportCollapsed || !hasTopIps || string.IsNullOrWhiteSpace(AnalyzeMessage))
        {
            _renderedTopIpChartSource = null;
            _renderedTopIpChartCanvasId = null;
            return;
        }

        var canvasId = IsCustomPromptReport ? "logParserTopIpChartCustom" : "logParserTopIpChart";
        if (ReferenceEquals(_renderedTopIpChartSource, topIpSource) && _renderedTopIpChartCanvasId == canvasId)
            return;

        try
        {
            var topIps = IsWorkspaceMode
                ? WorkspaceSummary!.TopIps.Select(item => new LogCountItem(item.Key, (int)Math.Min(item.Value, int.MaxValue))).ToList()
                : CachedTopIpAccess;
            if (await JS.InvokeAsync<bool>("logParserAnalysis.initTopIpChart", canvasId, topIps))
            {
                _renderedTopIpChartSource = topIpSource;
                _renderedTopIpChartCanvasId = canvasId;
            }
        }
        catch
        {
            // Chart rendering is supplemental; the report remains usable without it.
        }
    }
    private async Task LoadRuntimeAnalysisSettingsAsync()
    {
        try
        {
            var settings = await GetJsonFromBrowserAsync<LogAnalysisRuntimeSettings>("api/runtime/log-analysis-rules");
            LogAnalysisSettings = settings ?? new LogAnalysisRuntimeSettings();
            _analysisPayloadBuilder = null;
            _tableSummaryBuilder = null;
        }
        catch (Exception exception)
        {
            Logger.LogWarning("Loading log analysis runtime settings failed ({ErrorType}).", exception.GetType().Name);
            LogAnalysisSettings = new LogAnalysisRuntimeSettings();
            _analysisPayloadBuilder = null;
            _tableSummaryBuilder = null;
        }
    }

    private async Task LoadRecentAnalysisHistoryAsync()
    {
        try
        {
            var items = await GetJsonFromBrowserAsync<List<OllamaAnalysisEntry>>("api/ollama/history?take=8");
            RecentAnalysisEntries = items ?? [];
        }
        catch (Exception exception)
        {
            Logger.LogWarning("Loading recent log analysis history failed ({ErrorType}).", exception.GetType().Name);
            RecentAnalysisEntries = [];
        }
    }

    private async ValueTask DisposeClientUiAsync()
    {
        try
        {
            _ = JS.InvokeVoidAsync("monitorSettings.unwatch", "ollamaEnabled");
        }
        catch
        {
            // Ignore cleanup failures.
        }

        _settingsRef?.Dispose();
        try
        {
            if (_browserModulesLoaded)
            {
                await JS.InvokeVoidAsync("logParserAnalysis.dispose");
            }
        }
        catch (JSDisconnectedException)
        {
        }

        foreach (var module in _browserModules)
        {
            try
            {
                await module.DisposeAsync();
            }
            catch (JSDisconnectedException)
            {
                break;
            }
        }
    }
}
