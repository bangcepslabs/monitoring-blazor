using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;

namespace Monitoring.Blazor.Components.Pages;

public partial class LogParser
{
    private bool IsRunningExport { get; set; }
    private string? ExportMessage { get; set; }
    private bool IsAnalyzing { get; set; }
    private string? AnalyzeMessage { get; set; }
    private bool IsAnalysisReportCollapsed { get; set; }
    private bool IsRecentReportsCollapsed { get; set; }
    private bool IsFiltersCollapsed { get; set; }
    private bool IsQuestionTemplateDialogOpen { get; set; }
    private ElementReference _questionTemplateDialog;
    private bool LastAnalysisUsedFallback { get; set; }
    private string LastAnalysisSourceLabel { get; set; } = string.Empty;
    private string ServerName { get; set; } = string.Empty;
    private List<IBrowserFile> SelectedFiles { get; set; } = [];
    private List<ParsedLogRow> AllRows { get; set; } = [];
    private List<ParsedLogRow> FilteredRows { get; set; } = [];
    private List<KeyValuePair<string, long>> CachedStatusSummary { get; set; } = [];
    private List<KeyValuePair<string, long>> CachedTopUrls { get; set; } = [];
    private List<LogTrafficPath> AnalysisTrafficPaths { get; set; } = [];
    private long AnalysisScopeRowCount { get; set; }
    private List<LogCountItem> CachedTopIpAccess { get; set; } = [];
    private object? _renderedTopIpChartSource;
    private string? _renderedTopIpChartCanvasId;
    private long CachedUniqueIpCount { get; set; }
    private long CachedUniqueUrlCount { get; set; }
    private string? WorkspaceId { get; set; }
    private string? WorkspaceOwnerId { get; set; }
    private List<ParsedLogRow> WorkspacePageRows { get; set; } = [];
    private long WorkspaceFilteredCount { get; set; }
    private IisLogWorkspaceSummary? WorkspaceSummary { get; set; }
    private IisLogFilterCriteria AppliedWorkspaceCriteria { get; set; } = new();
    private bool IsLoadingWorkspacePage { get; set; }
    private bool IsWorkspaceMode => IsPreviewTruncated && !string.IsNullOrWhiteSpace(WorkspaceId);
    private readonly AsyncDebouncer _workspaceFilterDebouncer = new(TimeSpan.FromMilliseconds(350));

    private async Task EnsureWorkspaceOwnerAsync()
    {
        WorkspaceOwnerId ??= (await AuthenticationStateProvider.GetAuthenticationStateAsync())
            .User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrWhiteSpace(WorkspaceOwnerId))
        {
            throw new UnauthorizedAccessException("An authenticated workspace owner is required.");
        }
    }
    private int CurrentPage { get; set; } = 1;
    private int PageSize { get; set; } = 25;
    private bool UseVirtualize { get; set; } = false;
    private bool IsPreviewing { get; set; }
    private bool IsSaving { get; set; }
    private bool IsCancelling { get; set; }
    private double PreviewProgress { get; set; }
    private double SaveProgress { get; set; }
    private string PreviewStage { get; set; } = "Idle";
    private string SaveStage { get; set; } = "Idle";
    private bool FilterDirty { get; set; } = true;
    private bool UseOllama { get; set; } = true;
    private string AnalysisQuestion { get; set; } = string.Empty;
    private List<LogQuestionUriEvidence> QuestionUriEvidence { get; set; } = [];
    private static IReadOnlyList<AnalysisQuestionTemplate> AnalysisQuestionTemplates { get; } =
    [
        new("전체 요약과 우선순위", "Summary and priorities", "핵심 현황과 먼저 볼 항목을 정리합니다.", "Summarizes key findings and what to review first.", "현재 로그를 요약하고, 주요 이상 징후와 우선 확인할 항목을 근거와 함께 정리해줘. 로그에서 확인할 수 없는 내용은 추정이라고 표시해줘.", "Summarize these logs and list the main anomalies and review priorities with evidence. Mark anything not directly supported by the logs as an inference."),
        new("오류 응답 분석", "Error response analysis", "4xx·5xx 응답이 집중된 경로와 시간대를 찾습니다.", "Find paths and time periods with concentrated 4xx and 5xx responses.", "4xx·5xx 응답이 많은 URL과 시간대, 반복되는 패턴을 분석해줘. 로그 근거와 함께 가능한 원인을 구분해서 설명해줘.", "Analyze URLs and time periods with frequent 4xx and 5xx responses and identify recurring patterns. Separate log evidence from possible causes."),
        new("공격·취약 경로 탐색", "Attack and probe patterns", "관리자·설정·백업 경로 등에 대한 의심 접근을 확인합니다.", "Review suspicious access to admin, configuration, backup, and similar paths.", "관리자·설정·백업 등 민감한 경로에 대한 의심 접근이나 공격 시도를 찾아줘. 요청 경로, 상태 코드, 반복 횟수를 근거로 위험도를 설명해줘.", "Identify suspicious access or probing of sensitive paths such as admin, configuration, and backup locations. Explain the risk using requested paths, status codes, and repetition counts."),
        new("IP별 접근 패턴", "Access patterns by IP", "요청이 집중된 IP와 관찰된 행동을 정리합니다.", "Summarizes high volume IPs and their observed behavior.", "요청이 많은 IP를 중심으로 접근 경로와 상태 코드 패턴을 비교해줘. 차단이나 속도 제한을 검토할 대상이 있다면 근거와 함께 제안해줘.", "Compare request paths and status code patterns for high volume IPs. If any may warrant blocking or rate limiting, suggest them with supporting evidence."),
        new("트래픽 급증·봇 패턴", "Traffic spikes and bot patterns", "짧은 시간의 급증이나 자동화된 요청의 흔적을 살핍니다.", "Looks for short traffic bursts and signs of automated requests.", "시간대별 트래픽 변화를 살펴 급증 구간과 반복 요청 패턴을 찾아줘. 일반 사용자와 자동화된 접근을 구분할 수 있는 로그 근거도 설명해줘.", "Review traffic by time period for spikes and repeated request patterns. Explain what evidence in the logs may distinguish regular users from automated access."),
        new("대응 계획 작성", "Response plan", "로그에서 확인된 사실을 바탕으로 실행 가능한 점검 순서를 만듭니다.", "Creates actionable review steps based on observed log evidence.", "이 로그에서 확인된 문제를 중요도순으로 정리하고, 운영자가 다음에 확인할 점검 항목과 대응 방안을 제안해줘. 각 제안에 관련 로그 근거를 덧붙여줘.", "Rank the issues observed in these logs and suggest operational checks and responses. Include the relevant log evidence for each suggestion.")
    ];
    private bool IsCustomPromptReport => LastAnalysisSourceLabel.StartsWith("manual-question", StringComparison.Ordinal);
    private bool CanRunAnalyze => UseOllama && !IsAnalyzing && !IsCancellingAnalysis
        && (IsWorkspaceMode ? WorkspaceFilteredCount > 0 && !IsLoadingWorkspacePage && !_workspaceFilterDebouncer.IsPending : FilteredRows.Count > 0);
    private string AnalyzeButtonHint => !UseOllama
            ? Language.T("Ollama 사용이 꺼져 있습니다. 위 Ollama 항목을 ‘사용’으로 바꾸세요.", "Ollama is turned off. Set the Ollama option above to Enabled.")
            : IsAnalyzing
                ? Language.T("AI 분석을 진행 중입니다.", "AI analysis is already in progress.")
                : string.IsNullOrWhiteSpace(AnalysisQuestion)
                    ? Language.T("분석할 질문을 먼저 입력하세요.", "Enter a question to analyze first.")
                : IsPreviewTruncated && !IsWorkspaceMode
                    ? Language.T("대량 로그 작업공간을 불러오는 중입니다.", "The large-log workspace is loading.")
                : (IsWorkspaceMode ? WorkspaceFilteredCount == 0 : FilteredRows.Count == 0)
                    ? Language.T("현재 필터에 분석할 로그가 없습니다.", "There are no logs to analyze in the current filter.")
                : string.Empty;

    private void ApplyAnalysisQuestionTemplate(AnalysisQuestionTemplate template)
    {
        AnalysisQuestion = Language.T(template.PromptKo, template.PromptEn);
        IsQuestionTemplateDialogOpen = false;
    }

    [JSInvokable]
    public Task OnQuestionTemplateDialogClosedAsync() => InvokeAsync(() =>
    {
        if (!IsQuestionTemplateDialogOpen)
        {
            return;
        }

        IsQuestionTemplateDialogOpen = false;
        StateHasChanged();
    });

    private string FormatStatusCounts(IReadOnlyList<KeyValuePair<string, long>> counts)
        => counts.Count == 0
            ? Language.T("없음", "None")
            : string.Join(", ", counts.Select(item => $"{item.Key}: {item.Value:N0}"));

    private DotNetObjectReference<LogParser>? _settingsRef;
    private readonly List<IJSObjectReference> _browserModules = [];
    private bool _browserModulesLoaded;
    private CancellationTokenSource? _uploadCts;
    private CancellationTokenSource? _analysisCts;
    private bool IsCancellingAnalysis;
    private string? _analysisRequestId;
    private LogAnalysisRuntimeSettings LogAnalysisSettings { get; set; } = new();
    private LogAnalysisPayloadBuilder? _analysisPayloadBuilder;
    private LogAnalysisPayloadBuilder AnalysisPayloadBuilder =>
        _analysisPayloadBuilder ??= new LogAnalysisPayloadBuilder(LogAnalysisSettings);
    private IisLogTableSummaryBuilder? _tableSummaryBuilder;
    private IisLogTableSummaryBuilder TableSummaryBuilder =>
        _tableSummaryBuilder ??= new IisLogTableSummaryBuilder(LogAnalysisSettings);
    private List<OllamaAnalysisEntry> RecentAnalysisEntries { get; set; } = [];
    private static readonly JsonSerializerOptions AnalysisJsonOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };
    private const int MaxUploadFiles = 5;
    private const long MaxUploadBytes = 512L * 1024 * 1024;
    private string? UploadMessage { get; set; }
    private List<LogIpAggregate> ParsedAggregates { get; set; } = [];
    private long TotalParsedRows { get; set; }
    private bool IsPreviewTruncated { get; set; }
    private bool CanCopyBlockCandidates => GetBlockCandidateIps().Count > 0;
    private bool CanCopyRateLimitCandidates => GetRateLimitCandidateIps().Count > 0;
    private string OllamaEnabledChoice
    {
        get => UseOllama ? "Y" : "N";
        set
        {
            var next = string.Equals(value, "Y", StringComparison.OrdinalIgnoreCase);
            if (UseOllama == next)
            {
                return;
            }

            UseOllama = next;
            _ = SaveOllamaPreferenceAsync();
        }
    }

    private string _statusGroup = string.Empty;
    private string _statusCode = string.Empty;
    private string _urlQuery = string.Empty;
    private string _methodQuery = string.Empty;
    private string _textQuery = string.Empty;
    private string _excludeIpQuery = string.Empty;

    private string StatusGroup
    {
        get => _statusGroup;
        set => SetFilter(ref _statusGroup, value);
    }

    private string StatusCode
    {
        get => _statusCode;
        set => SetFilter(ref _statusCode, value);
    }

    private string UrlQuery
    {
        get => _urlQuery;
        set => SetFilter(ref _urlQuery, value);
    }

    private string MethodQuery
    {
        get => _methodQuery;
        set => SetFilter(ref _methodQuery, value);
    }

    private string TextQuery
    {
        get => _textQuery;
        set => SetFilter(ref _textQuery, value);
    }

    private string ExcludeIpQuery
    {
        get => _excludeIpQuery;
        set => SetFilter(ref _excludeIpQuery, value);
    }
    private string _dateFilter = string.Empty;
    private string _timeFilter = string.Empty;
    private string _ipFilter = string.Empty;
    private string _methodFilter = string.Empty;
    private string _uriFilter = string.Empty;
    private string _statusFilter = string.Empty;
    private string _referrerFilter = string.Empty;
    private string _agentFilter = string.Empty;

    private string DateFilter
    {
        get => _dateFilter;
        set { _dateFilter = value; FilterDirty = true; }
    }

    private string TimeFilter
    {
        get => _timeFilter;
        set { _timeFilter = value; FilterDirty = true; }
    }

    private string IpFilter
    {
        get => _ipFilter;
        set { _ipFilter = value; FilterDirty = true; }
    }

    private string MethodFilter
    {
        get => _methodFilter;
        set { _methodFilter = value; FilterDirty = true; }
    }

    private string UriFilter
    {
        get => _uriFilter;
        set { _uriFilter = value; FilterDirty = true; }
    }

    private string StatusFilter
    {
        get => _statusFilter;
        set { _statusFilter = value; FilterDirty = true; }
    }

    private string ReferrerFilter
    {
        get => _referrerFilter;
        set { _referrerFilter = value; FilterDirty = true; }
    }

    private string AgentFilter
    {
        get => _agentFilter;
        set { _agentFilter = value; FilterDirty = true; }
    }
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            try
            {
                foreach (var modulePath in new[]
                {
                    "./js/accessible-dialog.js",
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
                await JS.InvokeVoidAsync("accessibleDialog.bind", _questionTemplateDialog, _settingsRef);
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

        if (_browserModulesLoaded)
        {
            await JS.InvokeVoidAsync("accessibleDialog.sync", _questionTemplateDialog, IsQuestionTemplateDialogOpen);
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
    private bool MultiSort { get; set; } = false;
    private List<LogRowSort> Sorts { get; } = new()
    {
        new LogRowSort(nameof(ParsedLogRow.Date), true)
    };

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

    private void LoadHistoryEntry(OllamaAnalysisEntry entry)
    {
        AnalyzeMessage = entry.Response;
        QuestionUriEvidence = [];
        AnalysisTrafficPaths = [];
        AnalysisScopeRowCount = 0;
        LastAnalysisUsedFallback = !entry.Source.StartsWith("manual-question", StringComparison.Ordinal)
            && IsFallbackResponse(entry.Response);
        LastAnalysisSourceLabel = entry.Source;
    }

    public async ValueTask DisposeAsync()
    {
        CancelPendingWorkspaceFilterSearch();
        _workspaceFilterDebouncer.Dispose();
        try
        {
            _analysisCts?.Dispose();
            _ = JS.InvokeVoidAsync("monitorSettings.unwatch", "ollamaEnabled");
        }
        catch
        {
            // ignore cleanup failures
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
