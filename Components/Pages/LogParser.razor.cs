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
        && (IsWorkspaceMode ? WorkspaceFilteredCount > 0 && !IsLoadingWorkspacePage && _workspaceFilterDebounceCts is null : FilteredRows.Count > 0);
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

    private string FormatStatusCounts(IReadOnlyList<KeyValuePair<string, long>> counts)
        => counts.Count == 0
            ? Language.T("없음", "None")
            : string.Join(", ", counts.Select(item => $"{item.Key}: {item.Value:N0}"));

    private DotNetObjectReference<LogParser>? _settingsRef;
    private CancellationTokenSource? _uploadCts;
    private CancellationTokenSource? _analysisCts;
    private bool IsCancellingAnalysis;
    private string? _analysisRequestId;
    private CancellationTokenSource? _workspaceFilterDebounceCts;
    private const int WorkspaceFilterDebounceMilliseconds = 350;
    private LogAnalysisRuntimeSettings LogAnalysisSettings { get; set; } = new();
    private LogAnalysisPayloadBuilder? _analysisPayloadBuilder;
    private LogAnalysisPayloadBuilder AnalysisPayloadBuilder =>
        _analysisPayloadBuilder ??= new LogAnalysisPayloadBuilder(LogAnalysisSettings);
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
                UseOllama = await JS.InvokeAsync<bool>("monitorSettings.get", "ollamaEnabled", true);
                IsAnalysisReportCollapsed = await JS.InvokeAsync<bool>("monitorSettings.get", "logParser.analysisCollapsed", false);
                IsRecentReportsCollapsed = await JS.InvokeAsync<bool>("monitorSettings.get", "logParser.recentReportsCollapsed", false);
                _settingsRef = DotNetObjectReference.Create(this);
                await JS.InvokeVoidAsync("monitorSettings.watch", "ollamaEnabled", _settingsRef, nameof(OnOllamaPreferenceChanged));
                await LoadRuntimeAnalysisSettingsAsync();
                await LoadRecentAnalysisHistoryAsync();
                await JS.InvokeVoidAsync("logParserColumns.init", "#log-entries-grid", "logParser.columns");
                await InvokeAsync(StateHasChanged);
            }
            catch
            {
                UseOllama = true;
            }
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

    private List<LogCountItem> GetTopIpAccess(List<ParsedLogRow> rows, int take)
    {
        return rows
            .Where(x => !LogAnalysisPresentationService.IsStaticAssetPath(x.Uri) && !AnalysisPayloadBuilder.IsExcludedAnalysisIp(x.Ip) && !string.IsNullOrWhiteSpace(x.Ip))
            .GroupBy(x => x.Ip.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(group => new LogCountItem(group.Key, group.Count()))
            .OrderByDescending(item => item.Count)
            .ThenBy(item => item.Value, StringComparer.OrdinalIgnoreCase)
            .Take(take)
            .ToList();
    }

    private async Task LoadRuntimeAnalysisSettingsAsync()
    {
        try
        {
            var settings = await GetJsonFromBrowserAsync<LogAnalysisRuntimeSettings>("api/runtime/log-analysis-rules");
            LogAnalysisSettings = settings ?? new LogAnalysisRuntimeSettings();
            _analysisPayloadBuilder = null;
        }
        catch
        {
            LogAnalysisSettings = new LogAnalysisRuntimeSettings();
            _analysisPayloadBuilder = null;
        }
    }

    private async Task LoadRecentAnalysisHistoryAsync()
    {
        try
        {
            var items = await GetJsonFromBrowserAsync<List<OllamaAnalysisEntry>>("api/ollama/history?take=8");
            RecentAnalysisEntries = items ?? [];
        }
        catch
        {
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

    private async Task HandleFiles(InputFileChangeEventArgs args)
    {
        await EnsureWorkspaceOwnerAsync();
        UploadMessage = null;
        if (args.FileCount > MaxUploadFiles)
        {
            await RejectUpload(Language.T(
                $"파일을 {args.FileCount}개 선택했습니다. 한 번에 최대 {MaxUploadFiles}개까지 가능합니다.",
                $"You selected {args.FileCount} files. The limit is {MaxUploadFiles} files per batch."));
            return;
        }

        var files = args.GetMultipleFiles(MaxUploadFiles).ToList();
        var totalBytes = files.Sum(x => (long)x.Size);
        if (totalBytes > MaxUploadBytes)
        {
            await RejectUpload(Language.T(
                $"선택한 파일은 총 {FormatBytes(totalBytes)}입니다. 현재 한 번에 올릴 수 있는 최대 용량은 {FormatBytes(MaxUploadBytes)}입니다.",
                $"The selected files total {FormatBytes(totalBytes)}. The batch limit is {FormatBytes(MaxUploadBytes)}."));
            return;
        }

        await LogWorkspaceStore.DeleteAsync(WorkspaceId, ownerId: WorkspaceOwnerId);
        WorkspaceId = null;
        SelectedFiles = files;
        UploadMessage = null;
        AnalyzeMessage = $"Selected {files.Count} file(s), {FormatBytes(totalBytes)} total.";

        await ParseSelectedFilesAsync();
    }

    private async Task RejectUpload(string message)
    {
        await LogWorkspaceStore.DeleteAsync(WorkspaceId, ownerId: WorkspaceOwnerId);
        WorkspaceId = null;
        UploadMessage = message;
        AnalyzeMessage = null;
        SelectedFiles = [];
        AllRows = [];
        FilteredRows = [];
        ParsedAggregates = [];
        TotalParsedRows = 0;
        IsPreviewTruncated = false;
        WorkspacePageRows = [];
        WorkspaceFilteredCount = 0;
        WorkspaceSummary = null;
        FilterDirty = true;
        ResetPage();
    }

    private async Task ParseSelectedFilesAsync()
    {
        if (SelectedFiles.Count == 0)
        {
            AnalyzeMessage = "Please select one or more log files first.";
            return;
        }

        IsPreviewing = true;
        IsCancelling = false;
        _uploadCts?.Dispose();
        _uploadCts = new CancellationTokenSource();
        var token = _uploadCts.Token;
        PreviewProgress = 0;
        PreviewStage = "Preparing preview";
        UploadMessage = null;
        AnalyzeMessage = null;
        AllRows = [];
        FilteredRows = [];
        ParsedAggregates = [];
        TotalParsedRows = 0;
        IsPreviewTruncated = false;
        WorkspacePageRows = [];
        WorkspaceFilteredCount = 0;
        WorkspaceSummary = null;
        WorkspaceId = null;
        FilterDirty = true;
        ResetPage();
        await InvokeAsync(StateHasChanged);

        try
        {
            var parseResult = await LogPreviewService.ParseFilesAsync(
                SelectedFiles,
                MaxUploadBytes,
                DateTime.UtcNow,
                async (stage, progress) =>
                {
                    PreviewStage = stage;
                    PreviewProgress = progress;
                    await InvokeAsync(StateHasChanged);
                },
                token,
                ownerId: WorkspaceOwnerId!);

            AllRows = parseResult.PreviewRows;
            ParsedAggregates = parseResult.Aggregates;
            TotalParsedRows = parseResult.TotalRows;
            IsPreviewTruncated = parseResult.IsPreviewTruncated;
            if (IsPreviewTruncated)
            {
                UseVirtualize = false;
                WorkspaceId = parseResult.WorkspaceId;
                PreviewStage = "Calculating full-data summaries";
                PreviewProgress = 95;
                await InvokeAsync(StateHasChanged);
                AppliedWorkspaceCriteria = BuildFilterCriteria();
                var workspaceData = await QueryWorkspacePageAsync(WorkspaceId, AppliedWorkspaceCriteria, Sorts, 1, PageSize, token);
                WorkspaceSummary = workspaceData.Summary;
                WorkspaceFilteredCount = WorkspaceSummary.TotalRows;
                WorkspacePageRows = workspaceData.Rows;
            }
            else
            {
                await LogWorkspaceStore.DeleteAsync(parseResult.WorkspaceId, token, WorkspaceOwnerId);
                WorkspaceId = null;
            }
            FilteredRows = [];
            FilterDirty = true;
            ResetPage();

            PreviewStage = "Finalizing";
            PreviewProgress = 100;
            await InvokeAsync(StateHasChanged);
            AnalyzeMessage = $"Preview ready: {SelectedFiles.Count} file(s), {TotalParsedRows:N0} rows parsed.";
        }
        catch (OperationCanceledException)
        {
            AnalyzeMessage = "Parsing cancelled by user.";
        }
        catch (Exception ex)
        {
            Logger.LogWarning("Log preview failed ({ErrorType}).", ex.GetType().Name);
            AnalyzeMessage = LogParserFeedback.PreviewFailure(ex, Language);
        }
        finally
        {
            PreviewProgress = 100;
            PreviewStage = IsCancelling ? "Cancelling..." : "Done";
            IsPreviewing = false;
            IsCancelling = false;
            _uploadCts?.Dispose();
            _uploadCts = null;
        }
    }

    private async Task UpdateToServerAsync()
    {
        if (ParsedAggregates.Count == 0)
        {
            AnalyzeMessage = "No parsed rows available. Select files first.";
            return;
        }

        IsSaving = true;
        IsCancelling = false;
        _uploadCts?.Dispose();
        _uploadCts = new CancellationTokenSource();
        var token = _uploadCts.Token;
        SaveProgress = 0;
        SaveStage = "Preparing database save";
        AnalyzeMessage = null;
        await InvokeAsync(StateHasChanged);

        try
        {
            var serverName = string.IsNullOrWhiteSpace(ServerName) ? "unknown" : ServerName.Trim();
            var nowUtc = DateTime.UtcNow;
            var aggregateMap = ParsedAggregates;

            await using var db = await DbFactory.CreateDbContextAsync();
            await LogIpDailyStatsPersistenceService.AddAggregatesAsync(
                db,
                serverName,
                aggregateMap,
                nowUtc,
                async (index, total) =>
                {
                    SaveStage = $"Saving aggregate {index:N0}/{total:N0}";
                    SaveProgress = total == 0 ? 100 : index * 100.0 / total;
                    await InvokeAsync(StateHasChanged);
                },
                token);
            AnalyzeMessage = $"Database update completed: {aggregateMap.Count:N0} aggregate rows saved from {TotalParsedRows:N0} requests.";
        }
        catch (OperationCanceledException)
        {
            AnalyzeMessage = "Database update cancelled by user.";
        }
        catch (Exception ex)
        {
            Logger.LogWarning("Log aggregate save failed ({ErrorType}).", ex.GetType().Name);
            AnalyzeMessage = LogParserFeedback.ForFailure(LogParserOperation.SaveAggregates, Language);
        }
        finally
        {
            SaveProgress = 100;
            SaveStage = IsCancelling ? "Cancelling..." : "Done";
            IsSaving = false;
            IsCancelling = false;
            _uploadCts?.Dispose();
            _uploadCts = null;
        }
    }

    private Task CancelUploadAsync()
    {
        if (!(IsPreviewing || IsSaving))
        {
            return Task.CompletedTask;
        }

        IsCancelling = true;
        PreviewStage = "Cancelling...";
        SaveStage = "Cancelling...";
        _uploadCts?.Cancel();
        return InvokeAsync(StateHasChanged);
    }

    private async Task ClearSelectedFiles()
    {
        await LogWorkspaceStore.DeleteAsync(WorkspaceId, ownerId: WorkspaceOwnerId);
        WorkspaceId = null;
        SelectedFiles = [];
        UploadMessage = null;
        AllRows = [];
        FilteredRows = [];
        ParsedAggregates = [];
        TotalParsedRows = 0;
        IsPreviewTruncated = false;
        WorkspacePageRows = [];
        WorkspaceFilteredCount = 0;
        WorkspaceSummary = null;
        FilterDirty = true;
        ResetPage();
        PreviewProgress = 0;
        PreviewStage = "Idle";
        SaveStage = "Idle";
        AnalyzeMessage = null;
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unitIndex = 0;

        while (value >= 1024 && unitIndex < units.Length - 1)
        {
            value /= 1024;
            unitIndex++;
        }

        return $"{value:0.##} {units[unitIndex]}";
    }

    private List<ParsedLogRow> GetFilteredRows()
    {
        if (!FilterDirty)
        {
            return FilteredRows;
        }

        FilteredRows = IisLogQueryService.FilterAndSort(AllRows, BuildFilterCriteria(), Sorts);
        CachedStatusSummary = GetStatusSummary(FilteredRows);
        CachedTopUrls = GetTopUrls(FilteredRows, 8);
        CachedTopIpAccess = GetTopIpAccess(FilteredRows, 5);
        CachedUniqueIpCount = FilteredRows.Select(x => x.Ip).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).LongCount();
        CachedUniqueUrlCount = FilteredRows.Select(x => x.Uri).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).LongCount();
        FilterDirty = false;
        return FilteredRows;
    }

    private IisLogFilterCriteria BuildFilterCriteria() => new()
    {
        StatusGroup = StatusGroup,
        StatusCode = StatusCode,
        UrlQuery = UrlQuery,
        MethodQuery = MethodQuery,
        TextQuery = TextQuery,
        ExcludeIpQuery = ExcludeIpQuery,
        Date = DateFilter,
        Time = TimeFilter,
        Ip = IpFilter,
        Method = MethodFilter,
        Uri = UriFilter,
        Status = StatusFilter,
        Referrer = ReferrerFilter,
        UserAgent = AgentFilter
    };

    private List<ParsedLogRow> GetPagedRows(List<ParsedLogRow> filtered)
    {
        var totalPages = GetTotalPages(filtered.Count);
        if (CurrentPage > totalPages)
        {
            CurrentPage = totalPages;
        }

        if (CurrentPage < 1)
        {
            CurrentPage = 1;
        }

        return filtered
            .Skip((CurrentPage - 1) * PageSize)
            .Take(PageSize)
            .ToList();
    }

    private static List<KeyValuePair<string, long>> GetStatusSummary(List<ParsedLogRow> filtered)
    {
        return filtered
            .Where(x => !string.IsNullOrWhiteSpace(x.Status))
            .GroupBy(x => x.Status)
            .Select(g => new KeyValuePair<string, long>(g.Key, g.LongCount()))
            .OrderByDescending(x => x.Value)
            .ThenBy(x => x.Key, StringComparer.Ordinal)
            .ToList();
    }

    private static List<KeyValuePair<string, long>> GetTopUrls(List<ParsedLogRow> filtered, int take)
    {
        return filtered
            .Where(x => !string.IsNullOrWhiteSpace(x.Uri))
            .GroupBy(x => x.Uri)
            .Select(g => new KeyValuePair<string, long>(g.Key, g.LongCount()))
            .OrderByDescending(x => x.Value)
            .Take(take)
            .ToList();
    }

    private int GetTotalPages(int count)
    {
        if (count == 0)
        {
            return 1;
        }

        return (int)Math.Ceiling(count / (double)PageSize);
    }

    private int GetStartIndex(int count) => count == 0 ? 0 : ((CurrentPage - 1) * PageSize) + 1;

    private int GetEndIndex(int count) => Math.Min(CurrentPage * PageSize, count);

    private IEnumerable<int> GetVisiblePages(int count)
    {
        var totalPages = GetTotalPages(count);
        if (totalPages <= 0)
        {
            yield break;
        }

        var start = Math.Max(1, CurrentPage - 2);
        var end = Math.Min(totalPages, start + 4);

        if (end - start < 4)
        {
            start = Math.Max(1, end - 4);
        }

        for (var i = start; i <= end; i++)
        {
            yield return i;
        }
    }

    private bool ShouldShowLeadingEllipsis(int count)
    {
        var totalPages = GetTotalPages(count);
        if (totalPages <= 0) return false;

        var start = Math.Max(1, CurrentPage - 2);
        var end = Math.Min(totalPages, start + 4);

        if (end - start < 4)
        {
            start = Math.Max(1, end - 4);
        }

        return start > 1;
    }

    private bool ShouldShowTrailingEllipsis(int count)
    {
        var totalPages = GetTotalPages(count);
        if (totalPages <= 0) return false;

        var start = Math.Max(1, CurrentPage - 2);
        var end = Math.Min(totalPages, start + 4);

        return end < totalPages;
    }

    private async Task PrevPageAsync()
    {
        if (CurrentPage > 1)
        {
            CurrentPage--;
            await LoadWorkspacePageOnlyAsync();
        }
    }

    private async Task GoToFirstPageAsync()
    {
        CurrentPage = 1;
        await LoadWorkspacePageOnlyAsync();
    }

    private async Task NextPageAsync()
    {
        var totalPages = GetTotalPages(IsWorkspaceMode ? (int)Math.Min(WorkspaceFilteredCount, int.MaxValue) : GetFilteredRows().Count);
        if (CurrentPage < totalPages)
        {
            CurrentPage++;
            await LoadWorkspacePageOnlyAsync();
        }
    }

    private async Task GoToLastPageAsync()
    {
        CurrentPage = GetTotalPages(IsWorkspaceMode ? (int)Math.Min(WorkspaceFilteredCount, int.MaxValue) : GetFilteredRows().Count);
        await LoadWorkspacePageOnlyAsync();
    }

    private async Task GoToPageAsync(int page)
    {
        CurrentPage = page;
        await LoadWorkspacePageOnlyAsync();
    }

    private async Task OnPageSizeChanged(ChangeEventArgs e)
    {
        var value = e.Value?.ToString();
        if (int.TryParse(value, out var parsed) && parsed > 0)
        {
            PageSize = parsed;
            ResetPage();
            await LoadWorkspacePageOnlyAsync();
        }
    }

    private async Task ApplyWorkspaceFiltersAsync()
    {
        CancelPendingWorkspaceFilterSearch();
        ResetPage();
        await RefreshWorkspacePageAsync();
    }

    private void QueueWorkspaceFilterSearch()
    {
        if (!IsWorkspaceMode || IsPreviewing || IsSaving) return;

        CancelPendingWorkspaceFilterSearch();
        var debounceCts = new CancellationTokenSource();
        _workspaceFilterDebounceCts = debounceCts;
        _ = ApplyWorkspaceFiltersAfterDebounceAsync(debounceCts);
    }

    private async Task ApplyWorkspaceFiltersAfterDebounceAsync(CancellationTokenSource debounceCts)
    {
        try
        {
            await Task.Delay(WorkspaceFilterDebounceMilliseconds, debounceCts.Token);
            while (IsLoadingWorkspacePage)
            {
                await Task.Delay(50, debounceCts.Token);
            }

            if (debounceCts.IsCancellationRequested || !ReferenceEquals(_workspaceFilterDebounceCts, debounceCts) || !IsWorkspaceMode) return;
            ResetPage();
            await RefreshWorkspacePageAsync();
        }
        catch (OperationCanceledException)
        {
            // A more recent edit replaced this pending search.
        }
        finally
        {
            if (ReferenceEquals(_workspaceFilterDebounceCts, debounceCts)) _workspaceFilterDebounceCts = null;
            debounceCts.Dispose();
        }
    }

    private void CancelPendingWorkspaceFilterSearch()
    {
        var pending = _workspaceFilterDebounceCts;
        _workspaceFilterDebounceCts = null;
        if (pending is null) return;
        pending.Cancel();
        pending.Dispose();
    }

    private async Task RefreshWorkspacePageAsync()
    {
        if (!IsWorkspaceMode || IsLoadingWorkspacePage) return;

        IsLoadingWorkspacePage = true;
        await InvokeAsync(StateHasChanged);
        try
        {
            var criteria = BuildFilterCriteria();
            var workspaceData = await QueryWorkspacePageAsync(WorkspaceId!, criteria, Sorts, CurrentPage, PageSize, CancellationToken.None);
            AppliedWorkspaceCriteria = criteria;
            WorkspaceSummary = workspaceData.Summary;
            WorkspaceFilteredCount = WorkspaceSummary.TotalRows;
            var totalPages = GetTotalPages((int)Math.Min(WorkspaceFilteredCount, int.MaxValue));
            CurrentPage = Math.Clamp(CurrentPage, 1, totalPages);
            if (CurrentPage != workspaceData.Page)
            {
                workspaceData = await QueryWorkspacePageAsync(WorkspaceId!, criteria, Sorts, CurrentPage, PageSize, CancellationToken.None);
            }
            WorkspacePageRows = workspaceData.Rows;
        }
        catch (Exception exception)
        {
            Logger.LogWarning("Full log workspace query failed ({ErrorType}).", exception.GetType().Name);
            UploadMessage = LogParserFeedback.ForFailure(LogParserOperation.WorkspaceQuery, Language);
        }
        finally
        {
            IsLoadingWorkspacePage = false;
            await InvokeAsync(StateHasChanged);
        }
    }

    private async Task LoadWorkspacePageOnlyAsync()
    {
        if (!IsWorkspaceMode || IsLoadingWorkspacePage) return;

        CurrentPage = Math.Clamp(
            CurrentPage,
            1,
            GetTotalPages((int)Math.Min(WorkspaceFilteredCount, int.MaxValue)));
        IsLoadingWorkspacePage = true;
        await InvokeAsync(StateHasChanged);
        try
        {
            var stableSorts = Sorts.Select(sort => new LogRowSort(sort.Column, sort.Ascending)).ToList();
            WorkspacePageRows = await Task.Run(
                () => LogWorkspaceStore.GetPageAsync(
                    WorkspaceId!,
                    AppliedWorkspaceCriteria,
                    stableSorts,
                    CurrentPage,
                    PageSize,
                    CancellationToken.None,
                    WorkspaceOwnerId));
        }
        catch (Exception exception)
        {
            Logger.LogWarning("Log workspace page load failed ({ErrorType}).", exception.GetType().Name);
            UploadMessage = LogParserFeedback.ForFailure(LogParserOperation.WorkspaceQuery, Language);
        }
        finally
        {
            IsLoadingWorkspacePage = false;
            await InvokeAsync(StateHasChanged);
        }
    }

    private Task<(IisLogWorkspaceSummary Summary, List<ParsedLogRow> Rows, int Page)> QueryWorkspacePageAsync(
        string workspaceId,
        IisLogFilterCriteria criteria,
        IReadOnlyList<LogRowSort> sorts,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var stableSorts = sorts.Select(sort => new LogRowSort(sort.Column, sort.Ascending)).ToList();
        var requestedPage = Math.Max(1, page);
        return Task.Run(async () =>
        {
            var summary = await LogWorkspaceStore.GetSummaryAsync(workspaceId, criteria, cancellationToken, WorkspaceOwnerId);
            var rows = await LogWorkspaceStore.GetPageAsync(workspaceId, criteria, stableSorts, requestedPage, pageSize, cancellationToken, WorkspaceOwnerId);
            return (summary, rows, requestedPage);
        }, cancellationToken);
    }

    private void ResetPage() => CurrentPage = 1;

    private void SetFilter(ref string field, string? value)
    {
        field = value ?? string.Empty;
        FilterDirty = true;
        ResetPage();
    }

    private static string GetRowClass(ParsedLogRow row)
    {
        if (row.Status.StartsWith("5", StringComparison.Ordinal))
        {
            return "table-danger";
        }

        if (row.Status.StartsWith("4", StringComparison.Ordinal))
        {
            return "table-warning";
        }

        return string.Empty;
    }

    private async Task ToggleSort(string column)
    {
        var existing = Sorts.FirstOrDefault(x => x.Column == column);
        if (existing is not null)
        {
            existing.Ascending = !existing.Ascending;
        }
        else
        {
            if (!MultiSort)
            {
                Sorts.Clear();
            }
            Sorts.Add(new LogRowSort(column, true));
        }

        FilterDirty = true;
        ResetPage();
        await LoadWorkspacePageOnlyAsync();
    }

    private string SortIconClass(string column)
    {
        var existing = Sorts.FirstOrDefault(x => x.Column == column);
        if (existing is null)
        {
            return "bi bi-arrow-down-up";
        }

        return existing.Ascending ? "bi bi-caret-up-fill" : "bi bi-caret-down-fill";
    }

    private static string GetStatusBadgeClass(string? status)
    {
        if (!int.TryParse(status, out var code))
        {
            return "log-badge log-badge--neutral";
        }

        return code switch
        {
            >= 200 and < 300 => "log-badge log-badge--success",
            >= 300 and < 400 => "log-badge log-badge--info",
            >= 400 and < 500 => "log-badge log-badge--warning",
            >= 500 => "log-badge log-badge--danger",
            _ => "log-badge log-badge--neutral"
        };
    }

    private static string GetMethodBadgeClass(string? method)
    {
        var normalized = (method ?? string.Empty).Trim().ToUpperInvariant();
        return normalized switch
        {
            "GET" => "log-badge log-badge--method-get",
            "POST" => "log-badge log-badge--method-post",
            "PUT" => "log-badge log-badge--method-put",
            "DELETE" => "log-badge log-badge--method-delete",
            "PATCH" => "log-badge log-badge--method-patch",
            "HEAD" => "log-badge log-badge--method-head",
            "OPTIONS" => "log-badge log-badge--method-options",
            _ => "log-badge log-badge--neutral"
        };
    }

    private async Task ApplyPreset(string preset)
    {
        CancelPendingWorkspaceFilterSearch();
        await ClearFilters();
        ResetPage();
        switch (preset)
        {
            case "5xx":
                StatusGroup = "5";
                break;
            case "/api":
                UrlQuery = "/api";
                break;
            case "POST":
                MethodQuery = "POST";
                break;
        }
        await RefreshWorkspacePageAsync();
    }

    private async Task ClearFilters()
    {
        CancelPendingWorkspaceFilterSearch();
        StatusGroup = string.Empty;
        StatusCode = string.Empty;
        UrlQuery = string.Empty;
        MethodQuery = string.Empty;
        TextQuery = string.Empty;
        ExcludeIpQuery = string.Empty;
        DateFilter = string.Empty;
        TimeFilter = string.Empty;
        IpFilter = string.Empty;
        MethodFilter = string.Empty;
        UriFilter = string.Empty;
        StatusFilter = string.Empty;
        ReferrerFilter = string.Empty;
        AgentFilter = string.Empty;
        ResetPage();
        await RefreshWorkspacePageAsync();
    }

    private async Task ExportToExcel()
    {
        if (IsWorkspaceMode)
        {
            var criteria = BuildFilterCriteria();
            var values = new Dictionary<string, string>
            {
                ["statusGroup"] = criteria.StatusGroup,
                ["statusCode"] = criteria.StatusCode,
                ["urlQuery"] = criteria.UrlQuery,
                ["methodQuery"] = criteria.MethodQuery,
                ["textQuery"] = criteria.TextQuery,
                ["excludeIpQuery"] = criteria.ExcludeIpQuery,
                ["date"] = criteria.Date,
                ["time"] = criteria.Time,
                ["ip"] = criteria.Ip,
                ["method"] = criteria.Method,
                ["uri"] = criteria.Uri,
                ["status"] = criteria.Status,
                ["referrer"] = criteria.Referrer,
                ["userAgent"] = criteria.UserAgent,
                ["sorts"] = string.Join(',', Sorts.Select(sort => $"{sort.Column}:{(sort.Ascending ? "asc" : "desc")}"))
            };
            var queryString = string.Join('&', values.Select(pair => $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));
            var exportUri = new Uri(new Uri(NavigationManager.BaseUri), $"api/log-parser/workspaces/{WorkspaceId}/export?{queryString}");
            NavigationManager.NavigateTo(exportUri.ToString(), forceLoad: true);
            return;
        }

        var rows = GetFilteredRows();
        var header = "date,time,ip,method,uri,status,referrer,user_agent";
        var lines = new List<string> { header };

        foreach (var row in rows)
        {
            lines.Add(string.Join(separator: ",", new[]
            {
                Csv(row.Date),
                Csv(row.Time),
                Csv(row.Ip),
                Csv(row.Method),
                Csv(row.Uri),
                Csv(row.Status),
                Csv(row.Referrer),
                Csv(row.UserAgent)
            }));
        }

        var csv = "\uFEFF" + string.Join("\n", lines);
        await JS.InvokeVoidAsync("exporter.download", "log-export.csv", csv);
    }

    private async Task RunExportNow()
    {
        if (IsRunningExport)
        {
            return;
        }

        IsRunningExport = true;
        ExportMessage = null;
        try
        {
            var response = await JS.InvokeAsync<BrowserApiResponse>(
                "monitorSettings.postJson", "api/log-export/run", new { }, null);
            if (!response.Ok)
            {
                Logger.LogWarning("Log export request returned HTTP {StatusCode}.", response.Status);
                ExportMessage = LogParserFeedback.ForFailure(LogParserOperation.Export, Language);
                return;
            }

            var payload = string.IsNullOrWhiteSpace(response.Body)
                ? null
                : JsonSerializer.Deserialize<Dictionary<string, string>>(response.Body, JsonSerializerOptions.Web);
            ExportMessage = LogParserFeedback.ExportResult(payload?.GetValueOrDefault("message"), Language);
        }
        catch (Exception ex)
        {
            Logger.LogWarning("Log export request failed ({ErrorType}).", ex.GetType().Name);
            ExportMessage = LogParserFeedback.ForFailure(LogParserOperation.Export, Language);
        }
        finally
        {
            IsRunningExport = false;
        }
    }

    private async Task<BrowserApiResponse> PostJsonFromBrowserAsync<T>(string endpoint, T payload, CancellationToken cancellationToken)
        => await JS.InvokeAsync<BrowserApiResponse>("monitorSettings.postJson", cancellationToken, endpoint, payload, _analysisRequestId);

    private async Task RunAnalyze()
    {
        if (!CanRunAnalyze)
        {
            return;
        }

        var hasCustomQuestion = !string.IsNullOrWhiteSpace(AnalysisQuestion);
        var question = AnalysisQuestion.Trim();
        _renderedTopIpChartSource = null;
        _renderedTopIpChartCanvasId = null;
        IsAnalyzing = true;
        IsCancellingAnalysis = false;
        AnalysisTrafficPaths = [];
        AnalysisScopeRowCount = 0;
        QuestionUriEvidence = [];
        AnalyzeMessage = "AI 분석을 실행 중입니다. 완료되면 결과가 한 번에 표시됩니다.";
        LastAnalysisUsedFallback = false;
        LastAnalysisSourceLabel = "running";
        var analysisCts = new CancellationTokenSource();
        _analysisCts = analysisCts;
        _analysisRequestId = Guid.NewGuid().ToString("N");
        var ct = analysisCts.Token;
        var analysisPayloadBuilder = AnalysisPayloadBuilder;
        try
        {
            var workspaceMode = IsWorkspaceMode;
            var workspaceSummary = workspaceMode
                ? await LogWorkspaceStore.GetSummaryAsync(WorkspaceId!, AppliedWorkspaceCriteria, ct, WorkspaceOwnerId)
                : null;
            var filtered = workspaceMode ? new List<ParsedLogRow>() : GetFilteredRows();
            var fullCount = workspaceSummary?.TotalRows ?? filtered.Count;
            var applicationRequestCount = workspaceSummary?.ApplicationRequestCount
                ?? filtered.LongCount(row => !LogAnalysisPresentationService.IsStaticAssetPath(row.Uri));
            ct.ThrowIfCancellationRequested();
            var analysisRows = workspaceMode && !hasCustomQuestion
                ? await LogWorkspaceStore.GetAnalysisSampleAsync(WorkspaceId!, AppliedWorkspaceCriteria, IisLogPreviewService.MaxPreviewRows, ct, WorkspaceOwnerId)
                : hasCustomQuestion
                    ? filtered
                    : filtered.Where(row => !LogAnalysisPresentationService.IsStaticAssetPath(row.Uri)).ToList();
            var uriEvidence = Array.Empty<LogQuestionUriEvidence>();
            if (hasCustomQuestion)
            {
                var uriReferences = LogAnalysisQuestionPrompt.ExtractUriReferences(question);
                uriEvidence = workspaceMode
                    ? (await LogWorkspaceStore.GetQuestionUriEvidenceAsync(WorkspaceId!, new IisLogFilterCriteria(), uriReferences, ct, WorkspaceOwnerId)).ToArray()
                    : LogAnalysisQuestionPrompt.FindUriEvidence(AllRows, uriReferences).ToArray();
                QuestionUriEvidence = uriEvidence.ToList();
            }
            ct.ThrowIfCancellationRequested();
            string analysisJson;
            CompactLogAnalysisPayload? defaultAnalysisPayload = null;
            if (!hasCustomQuestion)
            {
                if (workspaceMode)
                {
                    AnalysisTrafficPaths = await LogWorkspaceStore.GetTopTrafficPathsAsync(WorkspaceId!, AppliedWorkspaceCriteria, 15, ct, WorkspaceOwnerId);
                    AnalysisScopeRowCount = applicationRequestCount;
                }
                else
                {
                    AnalysisTrafficPaths = await Task.Run(() => LogAnalysisPresentationService.SummarizePaths(analysisRows), ct);
                    AnalysisScopeRowCount = applicationRequestCount;
                }
                var staticAssetRequestCount = workspaceSummary?.StaticAssetRequests
                    ?? filtered.LongCount(row => LogAnalysisPresentationService.IsStaticAssetPath(row.Uri));
                defaultAnalysisPayload = await Task.Run(() => analysisPayloadBuilder.Build(analysisRows, ct, staticAssetRequestCount), ct);
                var payloadJson = JsonSerializer.Serialize(new
                {
                    StaticAssetRequestsExcluded = workspaceSummary?.StaticAssetRequests ?? defaultAnalysisPayload.ExcludedStaticAssetRequestCount,
                    SecurityAnalysis = defaultAnalysisPayload
                }, AnalysisJsonOptions);
                analysisJson = LogAnalysisPromptDefaults.BuildAggregatePrompt(payloadJson, applicationRequestCount, analysisRows.Count, workspaceMode);
            }
            else if (uriEvidence.Length > 0)
            {
                analysisJson = JsonSerializer.Serialize(new
                {
                    FilteredRowCount = fullCount,
                    EvidenceScope = "URI matches were queried from all uploaded log rows, independently of the current filters"
                }, AnalysisJsonOptions);
            }
            else if (workspaceSummary is not null)
            {
                var topPaths = await LogWorkspaceStore.GetTopTrafficPathsAsync(WorkspaceId!, AppliedWorkspaceCriteria, 50, ct, WorkspaceOwnerId);
                ct.ThrowIfCancellationRequested();
                analysisJson = JsonSerializer.Serialize(new
                {
                    EvidenceScope = "Aggregated from every non-static application request matching the current filters; static assets are excluded",
                    TotalApplicationRequests = workspaceSummary.ApplicationRequestCount,
                    UniqueApplicationIps = workspaceSummary.ApplicationUniqueIps,
                    UniqueApplicationUrls = workspaceSummary.ApplicationUniqueUrls,
                    StaticAssetRequestsExcluded = workspaceSummary.StaticAssetRequests,
                    StatusCounts = workspaceSummary.ApplicationStatusCounts,
                    workspaceSummary.TopUrls,
                    workspaceSummary.TopIps,
                    TopPaths = topPaths
                }, AnalysisJsonOptions);
            }
            else
            {
                var analysisPayload = await Task.Run(() => analysisPayloadBuilder.Build(filtered, ct), ct);
                ct.ThrowIfCancellationRequested();
                analysisJson = JsonSerializer.Serialize(analysisPayload, AnalysisJsonOptions);
            }
            var status5xxCount = workspaceSummary is not null
                ? workspaceSummary.ApplicationStatusCounts.Where(item => item.Key.StartsWith("5", StringComparison.Ordinal)).Sum(item => item.Value)
                : analysisRows.LongCount(x => !LogAnalysisPresentationService.IsStaticAssetPath(x.Uri) && x.Status.StartsWith("5", StringComparison.Ordinal));
            var totalRows = applicationRequestCount;
            var ratio = totalRows == 0 ? 0 : status5xxCount / (double)totalRows;
            var logDate = LogAnalysisPayloadBuilder.GetLogDate(analysisRows);
            var requestPayload = new
            {
                prompt = hasCustomQuestion
                    ? LogAnalysisQuestionPrompt.Build(question, analysisJson, fullCount, analysisRows.Count, false, uriEvidence)
                    : analysisJson,
                systemPrompt = hasCustomQuestion
                    ? LogAnalysisQuestionPrompt.QuestionSystemPrompt
                    : string.IsNullOrWhiteSpace(LogAnalysisSettings.AnalysisSystemPrompt)
                        ? LogAnalysisPromptDefaults.SystemPrompt
                        : LogAnalysisSettings.AnalysisSystemPrompt.Trim(),
                source = hasCustomQuestion
                    ? workspaceMode ? "manual-question-full-aggregate" : "manual-question"
                    : workspaceMode ? "manual-aggregated-sample" : "manual-aggregated",
                logDate,
                totalRows,
                status5xxCount,
                status5xxRatio = ratio
            };

            var response = await PostJsonFromBrowserAsync("api/ollama/analyze", requestPayload, ct);
            ct.ThrowIfCancellationRequested();

            if (!response.Ok)
            {
                Logger.LogWarning("Log AI analysis request returned HTTP {StatusCode}.", response.Status);
                AnalyzeMessage = LogParserFeedback.AiRequestFailure(response.Status, Language);
                LastAnalysisSourceLabel = "http-error";
                return;
            }

            var result = JsonSerializer.Deserialize<OllamaAnalyzeResponse>(response.Body ?? string.Empty, AnalysisJsonOptions);
            var modelResponse = string.IsNullOrWhiteSpace(result?.Response)
                ? Language.T("AI 분석 결과가 비어 있습니다.", "The AI response was empty.")
                : result.Response;
            if (!hasCustomQuestion && NeedsStructuredAnalysisFallback(modelResponse))
            {
                defaultAnalysisPayload ??= await Task.Run(() => analysisPayloadBuilder.Build(analysisRows, ct), ct);
                AnalyzeMessage = BuildFallbackAnalysisReport(defaultAnalysisPayload);
                LastAnalysisUsedFallback = true;
            }
            else
            {
                AnalyzeMessage = modelResponse;
                LastAnalysisUsedFallback = false;
            }

            if (workspaceMode && !hasCustomQuestion)
            {
                AnalyzeMessage = Language.T($"표본 분석 ({analysisRows.Count:N0}/{applicationRequestCount:N0} 페이지·엔드포인트 요청, 정적 파일 {workspaceSummary!.StaticAssetRequests:N0}건 제외, 오류 응답 우선)\n\n", $"Sample analysis ({analysisRows.Count:N0}/{applicationRequestCount:N0} page/endpoint requests, {workspaceSummary!.StaticAssetRequests:N0} static assets excluded, errors prioritized)\n\n") + AnalyzeMessage;
            }
            LastAnalysisSourceLabel = LastAnalysisUsedFallback
                ? "manual-fallback"
                : hasCustomQuestion
                    ? workspaceMode ? "manual-question-full-aggregate" : "manual-question"
                    : workspaceMode ? "manual-aggregated-sample" : "manual-aggregated";
            await LoadRecentAnalysisHistoryAsync();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            AnalyzeMessage = Language.T("AI 분석이 취소되었습니다.", "AI analysis was cancelled.");
            LastAnalysisUsedFallback = false;
            LastAnalysisSourceLabel = "cancelled";
        }
        catch (JSException) when (ct.IsCancellationRequested)
        {
            AnalyzeMessage = Language.T("AI 분석이 취소되었습니다.", "AI analysis was cancelled.");
            LastAnalysisUsedFallback = false;
            LastAnalysisSourceLabel = "cancelled";
        }
        catch (TaskCanceledException)
        {
            IsAnalyzing = false;
            AnalyzeMessage = "AI 분석 요청이 시간 초과되었습니다. 로그 양이 많으면 시간이 오래 걸릴 수 있어요. 잠시 후 다시 시도해주세요.";
            LastAnalysisUsedFallback = false;
            LastAnalysisSourceLabel = "timeout";
        }
        catch (Exception ex)
        {
            Logger.LogWarning("Log AI analysis failed ({ErrorType}).", ex.GetType().Name);
            AnalyzeMessage = LogParserFeedback.ForFailure(LogParserOperation.AiAnalysis, Language);
            LastAnalysisUsedFallback = false;
            LastAnalysisSourceLabel = "error";
        }
        finally
        {
            IsAnalyzing = false;
            if (ReferenceEquals(_analysisCts, analysisCts)) _analysisCts = null;
            analysisCts.Dispose();
            _analysisRequestId = null;
            await InvokeAsync(StateHasChanged);
        }
    }

    private async Task<T?> GetJsonFromBrowserAsync<T>(string endpoint)
    {
        var response = await JS.InvokeAsync<BrowserApiResponse>("monitorSettings.getJson", endpoint);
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

    private async Task SaveOllamaPreferenceAsync()
    {
        try
        {
            await JS.InvokeVoidAsync("monitorSettings.set", "ollamaEnabled", UseOllama);
        }
        catch
        {
            // ignore local storage failures
        }
    }

    [JSInvokable]
    public Task OnOllamaPreferenceChanged(bool enabled)
    {
        UseOllama = enabled;
        return InvokeAsync(StateHasChanged);
    }

    private async Task CancelAnalyzeAsync()
    {
        if (!IsAnalyzing)
        {
            return;
        }

        IsCancellingAnalysis = true;
        AnalyzeMessage = Language.T("AI 분석을 취소하는 중입니다.", "Cancelling AI analysis.");
        var requestId = _analysisRequestId;
        _analysisCts?.Cancel();
        await InvokeAsync(StateHasChanged);
        try
        {
            if (requestId is not null)
            {
                await JS.InvokeVoidAsync("monitorSettings.abortRequest", requestId);
            }
        }
        catch (Exception ex) when (ex is JSException or JSDisconnectedException)
        {
            AnalyzeMessage = Language.T("화면의 분석을 취소했지만 서버 요청 중단을 확인하지 못했습니다.", "The page cancelled analysis, but could not confirm that the server request stopped.");
        }
        finally
        {
            IsCancellingAnalysis = false;
            await InvokeAsync(StateHasChanged);
        }
    }

    private async Task CopyBlockCandidatesAsync()
    {
        var candidates = GetBlockCandidateIps();
        if (candidates.Count == 0) return;
        var content = string.Join(Environment.NewLine, candidates);
        var ok = await JS.InvokeAsync<bool>("monitorSettings.copyText", content);
        ExportMessage = ok
            ? Language.T($"차단 후보 IP {candidates.Count}개를 복사했습니다.", $"Copied {candidates.Count} block-candidate IPs.")
            : Language.T("클립보드 복사에 실패했습니다.", "Could not copy to the clipboard.");
        await InvokeAsync(StateHasChanged);
    }

    private async Task CopyRateLimitCandidatesAsync()
    {
        var candidates = GetRateLimitCandidateIps();
        if (candidates.Count == 0) return;
        var content = string.Join(Environment.NewLine, candidates);
        var ok = await JS.InvokeAsync<bool>("monitorSettings.copyText", content);
        ExportMessage = ok
            ? Language.T($"속도 제한 후보 IP {candidates.Count}개를 복사했습니다.", $"Copied {candidates.Count} rate-limit candidate IPs.")
            : Language.T("클립보드 복사에 실패했습니다.", "Could not copy to the clipboard.");
        await InvokeAsync(StateHasChanged);
    }

    private void ToggleAnalysisReportCollapsed()
    {
        IsAnalysisReportCollapsed = !IsAnalysisReportCollapsed;
        _ = JS.InvokeVoidAsync("monitorSettings.set", "logParser.analysisCollapsed", IsAnalysisReportCollapsed);
    }

    private void ToggleRecentReportsCollapsed()
    {
        IsRecentReportsCollapsed = !IsRecentReportsCollapsed;
        _ = JS.InvokeVoidAsync("monitorSettings.set", "logParser.recentReportsCollapsed", IsRecentReportsCollapsed);
    }

    private void ToggleFilters()
    {
        IsFiltersCollapsed = !IsFiltersCollapsed;
    }

    private List<string> GetBlockCandidateIps()
    {
        return LogAnalysisPresentationService.ParseBlockCandidateIps(AnalyzeMessage);
    }

    private List<string> GetRateLimitCandidateIps()
    {
        return LogAnalysisPresentationService.ParseRateLimitCandidateIps(AnalyzeMessage);
    }

    private string BuildQuestionSpecificAnalysis(List<ParsedLogRow> rows, CompactLogAnalysisPayload payload, string question)
    {
        string T(string korean, string english) => Language.T(korean, english);
        static IReadOnlyList<string> ExtractQuestionIps(string text)
        {
            var matches = System.Text.RegularExpressions.Regex.Matches(text, @"\b(?:\d{1,3}\.){3}\d{1,3}\b");
            return matches.Select(m => m.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        static bool ContainsAny(string text, params string[] keywords)
            => keywords.Any(keyword => text.Contains(keyword, StringComparison.OrdinalIgnoreCase));

        static int GetActionRank(string action) => action switch
        {
            "Block" => 4,
            "RateLimit" => 3,
            "Monitor" => 2,
            "Allow" => 1,
            _ => 0
        };

        string GetReviewVerdict(string action) => action switch
        {
            "Block" => T("차단 검토", "Consider blocking"),
            "RateLimit" => T("즉시 차단보다 속도 제한 권고", "Rate limiting is preferable to immediate blocking"),
            "Monitor" => T("즉시 차단 근거가 약해 모니터링 권고", "Evidence for immediate blocking is weak; monitor instead"),
            _ => T("즉시 차단 근거 부족", "Insufficient evidence for immediate blocking")
        };

        string FormatCountItems(IEnumerable<LogCountItem> items, int take = 5)
        {
            var values = items.Take(take).Select(x => $"{x.Value}({x.Count:N0})").ToList();
            return values.Count == 0 ? T("없음", "None") : string.Join(", ", values);
        }

        var normalizedQuestion = question.Trim();
        var questionIps = ExtractQuestionIps(normalizedQuestion);
        var isAdminQuestion = ContainsAny(normalizedQuestion, "관리자", "admin", "console", "dashboard", "manager", "login");
        var isConfigQuestion = ContainsAny(normalizedQuestion, "설정 파일", "config", "web.config", "appsettings", ".env", "credentials", "service-account", "serviceaccount");
        var isBackupQuestion = ContainsAny(normalizedQuestion, "백업", "backup", ".bak", ".old", ".zip");
        var isScriptProbeQuestion = ContainsAny(normalizedQuestion, "스크립트", "script", "shell", "phpmyadmin", "wp-admin", "wp-login", "exploit");
        var isXssQuestion = ContainsAny(normalizedQuestion, "xss", "스크립트 인젝션", "querystring", "쿼리스트링", "sql injection", "sqli", "인젝션");
        var isCrawlingQuestion = ContainsAny(normalizedQuestion, "크롤링", "크롤러", "스크래핑", "스크래퍼", "scraping", "crawler", "봇", "bot", "자동화", "대량 접근", "분산 접근", "ddos", "디도스");

        var lines = new List<string>
        {
            T("[추가 질문 답변]", "[Follow-up answer]"),
            T($"질문: {normalizedQuestion}", $"Question: {normalizedQuestion}")
        };

        if (questionIps.Count > 0)
        {
            lines.Add(T($"질문에서 추출한 IP {questionIps.Count:N0}개를 현재 필터의 원본 로그와 대조해 대응 수준을 다시 평가했습니다.", $"Rechecked {questionIps.Count:N0} IP(s) from your question against the filtered source logs and reassessed the recommended action."));

            var blockIps = new List<string>();
            var rateLimitIps = new List<string>();
            var monitorIps = new List<string>();
            var matchedRowsIps = new List<string>();
            var existingCandidateIps = payload.ScoredIps.Select(x => x.Ip)
                .Concat(payload.NotFoundScanIps.Select(x => x.Ip))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var ip in questionIps)
            {
                var ipRows = rows.Where(x => string.Equals(x.Ip?.Trim(), ip, StringComparison.OrdinalIgnoreCase)).ToList();
                if (ipRows.Count == 0)
                {
                    lines.Add(T($"- {ip}: 현재 분석 로그에서 확인되지 않습니다.", $"- {ip}: Not found in the logs currently being analyzed."));
                    continue;
                }

                matchedRowsIps.Add(ip);

                var total = ipRows.Count;
                var count200 = ipRows.Count(x => string.Equals(x.Status?.Trim(), "200", StringComparison.OrdinalIgnoreCase));
                var count404 = ipRows.Count(x => string.Equals(x.Status?.Trim(), "404", StringComparison.OrdinalIgnoreCase));
                var missingReferer = ipRows.Count(x => string.IsNullOrWhiteSpace(x.Referrer) || x.Referrer == "-");
                var topUrls = ipRows.Where(x => !string.IsNullOrWhiteSpace(x.Uri))
                    .GroupBy(x => x.Uri.Trim(), StringComparer.OrdinalIgnoreCase)
                    .Select(g => new LogCountItem(g.Key, g.Count()))
                    .OrderByDescending(x => x.Count)
                    .Take(3)
                    .ToList();
                var topUrl = topUrls.FirstOrDefault();
                var rescored = AnalysisPayloadBuilder.BuildScoredIp(ip, ipRows, rows.Count);
                var rescanned404 = count404 > 0
                    ? AnalysisPayloadBuilder.BuildNotFoundScanIp(ip, ipRows.Where(x => string.Equals(x.Status?.Trim(), "404", StringComparison.OrdinalIgnoreCase)).ToList())
                    : null;
                var action = GetActionRank(rescored.RecommendedAction) >= GetActionRank(rescanned404?.RecommendedAction ?? string.Empty)
                    ? rescored.RecommendedAction
                    : rescanned404!.RecommendedAction;
                var reasons = rescored.Reasons
                    .Concat(rescanned404?.Reasons ?? Array.Empty<string>())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var dominantUrl = !string.IsNullOrWhiteSpace(rescored.DominantUrl)
                    ? $"{rescored.DominantUrl} {rescored.DominantUrlRatio:P0}"
                    : "-";
                var verdict = GetReviewVerdict(action);

                lines.Add(T($"- {ip}: 총 {total:N0}건, 200={count200:N0}, 404={count404:N0}, 리퍼러 없음 {missingReferer / (double)total:P0}, 재평가 결과: {verdict}.", $"- {ip}: {total:N0} requests; 200={count200:N0}, 404={count404:N0}, no referrer={missingReferer / (double)total:P0}. Assessment: {verdict}."));
                if (topUrl is not null)
                {
                    lines.Add(T($"  주요 URL: {string.Join(", ", topUrls.Select(x => $"{x.Value}({x.Count:N0})"))}", $"  Top URLs: {string.Join(", ", topUrls.Select(x => $"{x.Value} ({x.Count:N0})"))}"));
                }
                lines.Add(T($"  집중도: 상위 URL 비중 {rescored.DominantUrlRatio:P0}, 대표 URL {dominantUrl}", $"  Concentration: top-URL share {rescored.DominantUrlRatio:P0}; leading URL {dominantUrl}"));
                if (reasons.Count > 0)
                {
                    lines.Add(T($"  근거: {string.Join(", ", reasons.Take(4))}", $"  Evidence: {string.Join(", ", reasons.Take(4))}"));
                }
                if (existingCandidateIps.Contains(ip))
                {
                    lines.Add(T("  기존 AI 요약의 대응 후보에도 포함되어 있습니다.", "  This IP was also included in the original AI candidate list."));
                }

                switch (action)
                {
                    case "Block":
                        blockIps.Add(ip);
                        break;
                    case "RateLimit":
                        rateLimitIps.Add(ip);
                        break;
                    default:
                        monitorIps.Add(ip);
                        break;
                }
            }

            if (matchedRowsIps.Count > 0)
            {
                lines.Add(T($"질문에 포함된 IP 중 현재 로그에서 확인된 IP: {string.Join(", ", matchedRowsIps)}", $"IPs from your question found in the current logs: {string.Join(", ", matchedRowsIps)}"));
            }

            if (blockIps.Count > 0)
            {
                lines.Add(T($"결론: 차단을 우선 검토할 IP는 {string.Join(", ", blockIps.Distinct(StringComparer.OrdinalIgnoreCase))}입니다.", $"Conclusion: consider prioritizing blocking for {string.Join(", ", blockIps.Distinct(StringComparer.OrdinalIgnoreCase))}."));
            }
            else if (rateLimitIps.Count > 0)
            {
                lines.Add(T($"결론: 속도 제한을 우선 검토할 IP는 {string.Join(", ", rateLimitIps.Distinct(StringComparer.OrdinalIgnoreCase))}입니다.", $"Conclusion: consider prioritizing rate limits for {string.Join(", ", rateLimitIps.Distinct(StringComparer.OrdinalIgnoreCase))}."));
            }
            else if (monitorIps.Count > 0)
            {
                lines.Add(T($"결론: 우선 모니터링할 IP는 {string.Join(", ", monitorIps.Distinct(StringComparer.OrdinalIgnoreCase))}입니다.", $"Conclusion: prioritize monitoring for {string.Join(", ", monitorIps.Distinct(StringComparer.OrdinalIgnoreCase))}."));
            }

            var likelyOverblocked = monitorIps.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (likelyOverblocked.Count > 0)
            {
                lines.Add(T($"재검토: 즉시 차단보다 모니터링이나 속도 제한이 적절해 보이는 IP는 {string.Join(", ", likelyOverblocked)}입니다.", $"Review: monitoring or rate limiting may be more appropriate than immediate blocking for {string.Join(", ", likelyOverblocked)}."));
            }
        }

        if (isAdminQuestion || isConfigQuestion || isBackupQuestion || isScriptProbeQuestion || isXssQuestion || isCrawlingQuestion)
        {
            if (isAdminQuestion)
            {
                lines.Add(payload.AdminPageProbes.Count > 0
                    ? T($"관리자 페이지 접근 시도가 있습니다. 주요 패턴: {FormatCountItems(payload.AdminPageProbes)}", $"Admin-page probes were detected. Top patterns: {FormatCountItems(payload.AdminPageProbes)}")
                    : T("현재 집계에서 뚜렷한 관리자 페이지 접근 시도는 확인되지 않았습니다.", "No notable admin-page probes were found in the current aggregates."));
            }

            if (isConfigQuestion)
            {
                lines.Add(payload.ConfigFileProbes.Count > 0
                    ? T($"설정 파일 접근 시도가 있습니다. 주요 패턴: {FormatCountItems(payload.ConfigFileProbes)}", $"Configuration-file probes were detected. Top patterns: {FormatCountItems(payload.ConfigFileProbes)}")
                    : T("현재 집계에서 뚜렷한 설정 파일 접근 시도는 확인되지 않았습니다.", "No notable configuration-file probes were found in the current aggregates."));
            }

            if (isBackupQuestion)
            {
                lines.Add(payload.BackupFileProbes.Count > 0
                    ? T($"백업 파일 접근 시도가 있습니다. 주요 패턴: {FormatCountItems(payload.BackupFileProbes)}", $"Backup-file probes were detected. Top patterns: {FormatCountItems(payload.BackupFileProbes)}")
                    : T("현재 집계에서 뚜렷한 백업 파일 접근 시도는 확인되지 않았습니다.", "No notable backup-file probes were found in the current aggregates."));
            }

            if (isScriptProbeQuestion)
            {
                lines.Add(payload.ScriptProbeUrls.Count > 0
                    ? T($"스크립트·관리 도구·익스플로잇 탐색이 감지되었습니다. 주요 패턴: {FormatCountItems(payload.ScriptProbeUrls)}", $"Script, admin-tool, or exploit probes were detected. Top patterns: {FormatCountItems(payload.ScriptProbeUrls)}")
                    : T("현재 집계에서 뚜렷한 스크립트·익스플로잇 탐색은 확인되지 않았습니다.", "No notable script or exploit probes were found in the current aggregates."));
            }

            if (isXssQuestion)
            {
                lines.Add(payload.SuspiciousQueryStrings.Count > 0
                    ? T($"의심스러운 쿼리 문자열 또는 XSS·인젝션 요청 흔적이 있습니다. 주요 패턴: {string.Join(", ", payload.SuspiciousQueryStrings.Take(5).Select(x => $"{x.QueryString}({x.Count:N0}회, {string.Join("/", x.Reasons.Take(2))})"))}", $"Suspicious query strings or possible XSS/injection requests were detected. Top patterns: {string.Join(", ", payload.SuspiciousQueryStrings.Take(5).Select(x => $"{x.QueryString} ({x.Count:N0}, {string.Join("/", x.Reasons.Take(2))})"))}")
                    : T("현재 집계에서 뚜렷한 XSS·인젝션 쿼리 흔적은 확인되지 않았습니다.", "No notable XSS or injection query patterns were found in the current aggregates."));
            }

            if (isCrawlingQuestion)
            {
                var crawlerUrls = payload.UrlAttackDetails
                    .Where(x => x.IsDistributedCrawler || x.IsDistributedDdosCandidate || x.Http200Count > 0 && x.NoRefererRatio >= 0.5)
                    .OrderByDescending(x => x.Score)
                    .ThenByDescending(x => x.TotalRequests)
                    .Take(5)
                    .ToList();
                var singleIpUrls = payload.UrlAttackDetails
                    .Where(x => !x.IsDistributedAccess && x.TopIpRatio >= 0.5)
                    .OrderByDescending(x => x.Score)
                    .ThenByDescending(x => x.TotalRequests)
                    .Take(5)
                    .ToList();
                var crawlerIps = payload.ScoredIps
                    .Where(x => x.RecommendedAction is "Block" or "RateLimit" or "Monitor")
                    .Where(x => x.BoardAccessCount > 0 || x.DominantUrlRatio >= 0.7 || x.RefererMissingRatio >= 0.8)
                    .OrderByDescending(x => x.Score)
                    .Take(8)
                    .ToList();

                if (crawlerUrls.Count > 0)
                {
                    lines.Add(T($"크롤링·자동화 접근 후보 URL: {string.Join("; ", crawlerUrls.Select(x => $"{x.Url}({x.RecommendedAction}, 총 {x.TotalRequests:N0}회, 200={x.Http200Count:N0}, 고유 IP {x.UniqueIpCount:N0}, 리퍼러 없음 {x.NoRefererRatio:P0}, 주요 IP {x.TopIp} {x.TopIpRatio:P0})"))}", $"Potential crawling/automation URLs: {string.Join("; ", crawlerUrls.Select(x => $"{x.Url} ({x.RecommendedAction}, {x.TotalRequests:N0} requests, 200={x.Http200Count:N0}, {x.UniqueIpCount:N0} unique IPs, no referrer={x.NoRefererRatio:P0}, top IP {x.TopIp} {x.TopIpRatio:P0})"))}"));
                    var distributed = crawlerUrls.Where(x => x.IsDistributedCrawler || x.IsDistributedDdosCandidate).ToList();
                    if (distributed.Count > 0)
                    {
                        lines.Add(T($"분산 접근 후보: {string.Join(", ", distributed.Select(x => $"{x.Url}(분산 점수 {x.DistributedAccessScore}, 상위 10개 IP 비중 {x.Top10IpRatio:P0})"))}. 여러 IP가 같은 URL을 반복 요청하므로 단일 IP 차단보다 URL별 속도 제한, 캐시/CDN, WAF를 우선 검토하세요.", $"Distributed-access candidates: {string.Join(", ", distributed.Select(x => $"{x.Url} (score {x.DistributedAccessScore}, top-10 IP share {x.Top10IpRatio:P0})"))}. Since multiple IPs repeatedly requested the same URL, prioritize URL-based rate limits, caching/CDN, and WAF over blocking a single IP."));
                    }
                }
                else
                {
                    lines.Add(T("현재 집계에서 정상 응답(200)을 포함한 반복·분산 크롤링 URL은 뚜렷하게 확인되지 않았습니다.", "No clear repeated or distributed crawling URLs with successful (200) responses were found in the current aggregates."));
                }

                if (singleIpUrls.Count > 0)
                {
                    lines.Add(T($"단일 IP 집중 후보: {string.Join("; ", singleIpUrls.Select(x => $"{x.Url}(주요 IP {x.TopIp} {x.TopIpRatio:P0}, 총 {x.TotalRequests:N0}회)"))}. IP 차단 여부와 함께 해당 URL 보호를 검토하세요.", $"Single-IP concentration candidates: {string.Join("; ", singleIpUrls.Select(x => $"{x.Url} (top IP {x.TopIp} {x.TopIpRatio:P0}, {x.TotalRequests:N0} requests)"))}. Review URL protection alongside any IP blocking."));
                }

                if (crawlerIps.Count > 0)
                {
                    lines.Add(T($"크롤링 의심 IP: {string.Join(", ", crawlerIps.Select(x => $"{x.Ip}({x.RecommendedAction}, 점수={x.Score}, 주요 URL {x.DominantUrl} {x.DominantUrlRatio:P0}, 리퍼러 없음 {x.RefererMissingRatio:P0})"))}", $"Potential crawler IPs: {string.Join(", ", crawlerIps.Select(x => $"{x.Ip} ({x.RecommendedAction}, score={x.Score}, top URL {x.DominantUrl} {x.DominantUrlRatio:P0}, no referrer={x.RefererMissingRatio:P0})"))}"));
                }

                lines.Add(crawlerUrls.Any(x => x.IsDistributedDdosCandidate)
                    ? T("판단: 분산 DDoS 의심 URL이 있어 개별 IP 차단만으로는 부족할 수 있습니다. URL별 속도 제한과 WAF/CDN 방어를 우선 검토하세요.", "Assessment: a URL may be facing distributed DDoS traffic, so blocking individual IPs may not be enough. Prioritize URL-based rate limiting and WAF/CDN protection.")
                    : crawlerUrls.Any(x => x.IsDistributedCrawler)
                        ? T("판단: 분산 크롤링·스크래핑이 의심됩니다. 게시판·조회 URL의 요청 빈도와 리퍼러 없는 정상 응답(200) 요청을 제한하세요.", "Assessment: distributed crawling or scraping is suspected. Rate-limit board/lookup URLs and successful (200) requests without a referrer.")
                        : singleIpUrls.Count > 0
                            ? T("판단: 단일 IP에 집중된 자동화 접근이 더 뚜렷합니다. 해당 IP와 반복 요청 URL을 함께 제한하는 방안을 검토하세요.", "Assessment: automated access is concentrated on one IP. Consider rate-limiting both that IP and the repeatedly requested URLs.")
                            : T("판단: 뚜렷한 크롤링 후보가 적습니다. 모니터링을 유지하며 반복 요청 URL을 살펴보세요.", "Assessment: there are few clear crawling candidates. Continue monitoring repeated URL requests."));
            }

            var related404Ips = payload.NotFoundScanIps
                .Where(x =>
                    (isAdminQuestion && x.HasAdminProbe) ||
                    (isConfigQuestion && x.HasConfigProbe) ||
                    (isBackupQuestion && x.HasBackupProbe))
                .Take(5)
                .ToList();

            if (related404Ips.Count > 0)
            {
                lines.Add(T($"관련 404 대응 후보 IP: {string.Join(", ", related404Ips.Select(x => $"{x.Ip}({x.RecommendedAction}, 404={x.NotFoundCount:N0})"))}", $"Related IPs for 404 activity: {string.Join(", ", related404Ips.Select(x => $"{x.Ip} ({x.RecommendedAction}, 404={x.NotFoundCount:N0})"))}"));
            }
        }

        return lines.Count > 2 ? string.Join(Environment.NewLine, lines) : string.Empty;
    }

    private static string Csv(string? value)
    {
        var v = value ?? string.Empty;
        if (v.Contains('"') || v.Contains(',') || v.Contains('\n') || v.Contains('\r'))
        {
            v = v.Replace("\"", "\"\"");
            return $"\"{v}\"";
        }
        return v;
    }

    private async Task ScrollToTop()
    {
        await JS.InvokeVoidAsync("window.scrollTo", new { top = 0, left = 0, behavior = "smooth" });
    }

    private async Task ResetColumnWidthsAsync()
    {
        await JS.InvokeVoidAsync("logParserColumns.reset", "#log-entries-grid", "logParser.columns");
    }



    public void Dispose()
    {
        CancelPendingWorkspaceFilterSearch();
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
    }

    private sealed record BrowserApiResponse(bool Ok, int Status, string? Body);
    private sealed record OllamaAnalyzeResponse(string? Response);
    private sealed record AnalysisQuestionTemplate(string TitleKo, string TitleEn, string DescriptionKo, string DescriptionEn, string PromptKo, string PromptEn);

    private string BuildFallbackAnalysisReport(CompactLogAnalysisPayload payload)
    {
        string T(string korean, string english) => Language.T(korean, english);
        string FormatReasons(IReadOnlyList<string> reasons, int take = 3)
            => reasons.Count == 0 ? T("근거 없음", "No specific evidence") : string.Join(", ", reasons.Take(take));

        string DescribeUrlPattern(UrlAttackDetailItem item)
        {
            if (item.IsDistributedDdosCandidate)
            {
                return T("분산 DDoS 또는 대량 요청 의심", "Possible distributed DDoS or high-volume traffic");
            }

            if (item.IsDistributedCrawler)
            {
                return T("분산 크롤링 또는 스크래핑 의심", "Possible distributed crawling or scraping");
            }

            if (item.TopIpRatio >= 0.7)
            {
                return T("단일 IP 집중형 스크래핑 의심", "Possible scraping concentrated on one IP");
            }

            if (item.Http404Count > 0 && item.Http404Count >= item.Http200Count)
            {
                return T("404 기반 스캔 또는 탐색성 접근 의심", "Possible 404 scanning or probing");
            }

            if (item.Http200Count > 0 && item.NoRefererRatio >= 0.5)
            {
                return T("정상 응답을 이용한 자동화 접근 의심", "Possible automated access receiving successful responses");
            }

            return T("반복 접근 패턴 관찰", "Repeated access pattern observed");
        }

        string DescribeAction(string action) => action switch
        {
            "Block" => T("차단 검토", "Consider blocking"),
            "RateLimit" => T("속도 제한 검토", "Consider rate limiting"),
            "Monitor" => T("모니터링", "Monitor"),
            _ => T("추가 관찰 필요", "Further review needed")
        };

        string FormatIpList(IEnumerable<string> ips)
        {
            var values = ips
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            return values.Count == 0 ? T("없음", "None") : string.Join(", ", values);
        }

        var topAttackUrls = payload.TopUrlAttackCandidates.Take(3).ToList();
        var topScoredIps = payload.ScoredIps
            .Where(x => x.RecommendedAction is "Block" or "RateLimit" or "Monitor")
            .ToList();
        var top404Ips = payload.NotFoundScanIps.Take(5).ToList();
        var boardUrls = payload.BoardAttackCandidates.Take(3).ToList();
        var top404Urls = payload.Top404Urls.Take(3).ToList();

        var blockCandidates = payload.ScoredIps
            .Where(x => x.RecommendedAction == "Block")
            .Select(x => x.Ip)
            .Concat(payload.NotFoundScanIps.Where(x => x.RecommendedAction == "Block").Select(x => x.Ip))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var rateLimitCandidates = payload.ScoredIps
            .Where(x => x.RecommendedAction == "RateLimit")
            .Select(x => x.Ip)
            .Concat(payload.NotFoundScanIps.Where(x => x.RecommendedAction == "RateLimit").Select(x => x.Ip))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(10)
            .ToList();
        var monitorCandidates = payload.ScoredIps
            .Where(x => x.RecommendedAction == "Monitor")
            .Select(x => x.Ip)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(10)
            .ToList();
        var suspiciousQueries = payload.SuspiciousQueryStrings.Take(5).ToList();
        var topAttack = payload.AttackSummary;
        var blockUrlCount = payload.UrlAttackDetails.Count(x => x.RecommendedAction == "Block");
        var rateLimitUrlCount = payload.UrlAttackDetails.Count(x => x.RecommendedAction == "RateLimit");
        var distributedUrls = payload.UrlAttackDetails.Where(x => x.IsDistributedAttackCandidate).OrderByDescending(x => x.Score).Take(3).ToList();
        var singleIpUrls = payload.UrlAttackDetails.Where(x => !x.IsDistributedAttackCandidate && x.TopIpRatio >= 0.7).OrderByDescending(x => x.Score).Take(3).ToList();
        var highRisk404Ips = payload.NotFoundScanIps.Where(x => x.RecommendedAction is "Block" or "RateLimit").Take(5).ToList();
        var adminProbes = payload.AdminPageProbes.Take(5).ToList();
        var backupProbes = payload.BackupFileProbes.Take(5).ToList();
        var configProbes = payload.ConfigFileProbes.Take(5).ToList();
        var scriptProbes = payload.ScriptProbeUrls.Take(5).ToList();
        var topBlockUrl = topAttackUrls.FirstOrDefault(x => x.RecommendedAction == "Block") ?? topAttackUrls.FirstOrDefault();
        var topBlockIp = payload.ScoredIps.FirstOrDefault(x => x.RecommendedAction == "Block")
            ?? payload.ScoredIps.FirstOrDefault(x => x.RecommendedAction == "RateLimit")
            ?? payload.ScoredIps.FirstOrDefault();

        var summaryText = topAttack.TopTargetUrlRequestCount > 0
            ? T($"최우선 대상은 {topAttack.TopTargetUrl}이며, 요청 {topAttack.TopTargetUrlRequestCount:N0}건이 집중되었습니다.", $"The top target is {topAttack.TopTargetUrl}, which received {topAttack.TopTargetUrlRequestCount:N0} requests.")
            : T("뚜렷한 단일 공격 대상 URL은 적지만 반복 접근 및 404 스캔 흔적이 있습니다.", "No single URL stands out as a clear attack target, but repeated access and 404 scanning patterns were detected.");

        var riskText =
            blockUrlCount >= 3 || blockCandidates.Count >= 5
                ? T("높음 — 차단 또는 속도 제한을 검토할 항목이 있습니다.", "High — some items may warrant blocking or rate limiting.")
                : rateLimitUrlCount >= 2 || rateLimitCandidates.Count >= 3
                    ? T("중간 이상 — 선제적인 속도 제한과 모니터링이 필요합니다.", "Moderate to high — proactive rate limiting and monitoring are recommended.")
                    : T("관찰 필요 — 반복 접근 패턴을 계속 확인하세요.", "Monitor for further repeated access patterns.");

        var lines = new List<string>
        {
            T("[전체 요약]", "[Overview]"),
            T($"분석 {payload.AnalyzedRequestCount:N0}건 · 제외 {payload.ExcludedRequestCount:N0}건 · 리퍼러 없음 {payload.RefererMissingRatio:P0}", $"Analyzed: {payload.AnalyzedRequestCount:N0} · Excluded: {payload.ExcludedRequestCount:N0} · No referrer: {payload.RefererMissingRatio:P0}"),
            payload.ExcludedStaticAssetRequestCount > 0
                ? T($"정적 파일 요청 {payload.ExcludedStaticAssetRequestCount:N0}건은 보안 후보 점수화에서 제외했습니다.", $"Excluded {payload.ExcludedStaticAssetRequestCount:N0} static-asset requests from security scoring.")
                : string.Empty,
            summaryText,
            topBlockUrl is not null
                ? T($"우선 검토 URL: {topBlockUrl.Url} · {DescribeAction(topBlockUrl.RecommendedAction)}", $"Priority URL: {topBlockUrl.Url} · {DescribeAction(topBlockUrl.RecommendedAction)}")
                : string.Empty,
            topBlockIp is not null
                ? T($"우선 검토 IP: {topBlockIp.Ip} · {DescribeAction(topBlockIp.RecommendedAction)}", $"Priority IP: {topBlockIp.Ip} · {DescribeAction(topBlockIp.RecommendedAction)}")
                : string.Empty,
            "",
            T("[위험도]", "[Risk level]"),
            riskText,
            distributedUrls.Count > 0
                ? T($"분산 접근 후보 {distributedUrls.Count:N0}개 — IP 차단만으로는 부족할 수 있습니다.", $"{distributedUrls.Count:N0} distributed-access candidate(s) — blocking IPs alone may not be sufficient.")
                : T("현재는 단일 IP 또는 소수 IP에 집중된 접근 패턴이 더 많습니다.", "Current candidates are mostly concentrated on one or a small number of IPs."),
            "",
            T("[공격 의심 URL]", "[Suspicious URLs]"),
            topAttackUrls.Count > 0
                ? string.Join(Environment.NewLine, topAttackUrls.Select(x =>
                    $"- {x.Url} · {DescribeAction(x.RecommendedAction)} · 요청 {x.TotalRequests:N0} · 고유 IP {x.UniqueIpCount:N0} · 상위 IP 점유 {x.TopIpRatio:P0}"))
                : T("뚜렷한 공격 URL 후보가 충분하지 않습니다.", "There are not enough clear suspicious-URL candidates."),
            boardUrls.Count > 0
                ? T($"게시판·조회 URL: {string.Join(" · ", boardUrls.Select(x => $"{x.Url} ({x.TotalRequests:N0}건)"))}", $"Board/lookup URLs: {string.Join(" · ", boardUrls.Select(x => $"{x.Url} ({x.TotalRequests:N0} requests)"))}")
                : string.Empty,
            distributedUrls.Count > 0
                ? T($"분산 접근: {string.Join(" · ", distributedUrls.Select(x => $"{x.Url} (고유 IP {x.UniqueIpCount:N0})"))}", $"Distributed access: {string.Join(" · ", distributedUrls.Select(x => $"{x.Url} ({x.UniqueIpCount:N0} unique IPs)"))}")
                : string.Empty,
            singleIpUrls.Count > 0
                ? T($"단일 IP 집중: {string.Join(" · ", singleIpUrls.Select(x => $"{x.Url} ({x.TopIpRatio:P0})"))}", $"Single-IP concentration: {string.Join(" · ", singleIpUrls.Select(x => $"{x.Url} ({x.TopIpRatio:P0})"))}")
                : string.Empty,
            "",
            T("[의심 IP]", "[Suspicious IPs]"),
            topScoredIps.Count > 0
                ? string.Join(Environment.NewLine, topScoredIps.Select(x =>
                    $"- {x.Ip} · {DescribeAction(x.RecommendedAction)} · 점수 {x.Score} · 요청 {x.RequestCount:N0} · 주요 URL {x.DominantUrl}"))
                : T("차단 또는 제한을 검토할 IP가 충분하지 않습니다.", "There are not enough IP candidates for blocking or rate limiting."),
            top404Ips.Count > 0
                ? T($"404 스캔: {string.Join(" · ", top404Ips.Select(x => $"{x.Ip} (404 {x.NotFoundCount:N0})"))}", $"404 scans: {string.Join(" · ", top404Ips.Select(x => $"{x.Ip} ({x.NotFoundCount:N0} requests)"))}")
                : string.Empty,
            adminProbes.Count > 0
                ? T($"관리자 페이지 접근 시도: {string.Join("; ", adminProbes.Select(x => $"{x.Value}({x.Count:N0})"))}", $"Admin-page probes: {string.Join("; ", adminProbes.Select(x => $"{x.Value} ({x.Count:N0})"))}")
                : string.Empty,
            backupProbes.Count > 0
                ? T($"백업 파일 접근 시도: {string.Join("; ", backupProbes.Select(x => $"{x.Value}({x.Count:N0})"))}", $"Backup-file probes: {string.Join("; ", backupProbes.Select(x => $"{x.Value} ({x.Count:N0})"))}")
                : string.Empty,
            configProbes.Count > 0
                ? T($"설정 파일 접근 시도: {string.Join("; ", configProbes.Select(x => $"{x.Value}({x.Count:N0})"))}", $"Configuration-file probes: {string.Join("; ", configProbes.Select(x => $"{x.Value} ({x.Count:N0})"))}")
                : string.Empty,
            scriptProbes.Count > 0
                ? T($"스크립트·익스플로잇 탐색 시도: {string.Join("; ", scriptProbes.Select(x => $"{x.Value}({x.Count:N0})"))}", $"Script/exploit probes: {string.Join("; ", scriptProbes.Select(x => $"{x.Value} ({x.Count:N0})"))}")
                : string.Empty,
            suspiciousQueries.Count > 0
                ? T($"의심 쿼리 문자열: {string.Join("; ", suspiciousQueries.Select(x => $"{x.QueryString}({x.Count:N0}회, {FormatReasons(x.Reasons, 2)})"))}", $"Suspicious query strings: {string.Join("; ", suspiciousQueries.Select(x => $"{x.QueryString} ({x.Count:N0}, {FormatReasons(x.Reasons, 2)})"))}")
                : string.Empty,
            "",
            T("[대응 후보]", "[Recommended actions]"),
            T($"차단 검토: {FormatIpList(blockCandidates)}", $"Consider blocking: {FormatIpList(blockCandidates)}") + Environment.NewLine +
            T($"속도 제한 검토: {FormatIpList(rateLimitCandidates)}", $"Consider rate limiting: {FormatIpList(rateLimitCandidates)}") + Environment.NewLine +
            T($"모니터링: {FormatIpList(monitorCandidates)}", $"Monitor: {FormatIpList(monitorCandidates)}"),
            topBlockUrl is not null
                ? T($"우선 보호 검토 URL: {topBlockUrl.Url} ({DescribeUrlPattern(topBlockUrl)}, {DescribeAction(topBlockUrl.RecommendedAction)})", $"Priority URL to protect: {topBlockUrl.Url} ({DescribeUrlPattern(topBlockUrl)}, {DescribeAction(topBlockUrl.RecommendedAction)})")
                : string.Empty,
            "",
            T("[대응 방안]", "[Response plan]"),
            FallbackResponsePlanService.Build(new FallbackResponsePlanEvidence(
                topAttackUrls.Any(x => x.IsDistributedDdosCandidate),
                topAttackUrls.Any(x => x.Http200Count > 0 && x.TopIpRatio >= 0.5),
                top404Ips.Any(),
                topScoredIps.Any(x => x.SuspiciousQueryCount > 0) || payload.SuspiciousQueryStrings.Any(),
                topScoredIps.Any(x => x.BoardAccessCount >= 20)), Language.IsKorean)
        };

        if (top404Urls.Count > 0 || highRisk404Ips.Count > 0)
        {
            lines.Add(T($"404 집중 URL: {(top404Urls.Count > 0 ? string.Join(", ", top404Urls.Select(x => $"{x.Value}({x.Count:N0})")) : "없음")}", $"Top 404 URLs: {(top404Urls.Count > 0 ? string.Join(", ", top404Urls.Select(x => $"{x.Value} ({x.Count:N0})")) : "None")}"));
            lines.Add(T($"404 우선 차단·제한 검토 IP: {(highRisk404Ips.Count > 0 ? string.Join(", ", highRisk404Ips.Select(x => $"{x.Ip}({x.RecommendedAction})")) : "없음")}", $"IPs to consider blocking or rate-limiting for 404 activity: {(highRisk404Ips.Count > 0 ? string.Join(", ", highRisk404Ips.Select(x => $"{x.Ip} ({DescribeAction(x.RecommendedAction)})")) : "None")}"));
        }

        return string.Join(Environment.NewLine, lines.Where(line => !string.IsNullOrWhiteSpace(line)));
    }

    private static bool IsFallbackResponse(string? response)
    {
        if (string.IsNullOrWhiteSpace(response))
        {
            return false;
        }

        return response.Contains("로컬 집계 기반 fallback", StringComparison.OrdinalIgnoreCase)
            || response.Contains("[전체 요약]", StringComparison.Ordinal)
               && response.Contains("[차단 후보]", StringComparison.Ordinal)
               && response.Contains("[대응 방안]", StringComparison.Ordinal);
    }

    private static bool NeedsStructuredAnalysisFallback(string? response)
        => string.IsNullOrWhiteSpace(response)
            || LogAnalysisPresentationService.ParseSections(response).Count < 2;
}
