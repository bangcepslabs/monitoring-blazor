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
                    : LogAnalysisQuestionPrompt.FindUriEvidence(AllRows, uriReferences, ct).ToArray();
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
                    AnalysisTrafficPaths = await Task.Run(() => LogAnalysisPresentationService.SummarizePaths(analysisRows, cancellationToken: ct), ct);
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
            var logDate = LogAnalysisPayloadBuilder.GetLogDate(analysisRows, ct);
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
        => LogQuestionAnswerBuilder.Build(rows, payload, question, AnalysisPayloadBuilder, Language);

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

    private sealed record BrowserApiResponse(bool Ok, int Status, string? Body);
    private sealed record OllamaAnalyzeResponse(string? Response);
    private sealed record AnalysisQuestionTemplate(string TitleKo, string TitleEn, string DescriptionKo, string DescriptionEn, string PromptKo, string PromptEn);

    private string BuildFallbackAnalysisReport(CompactLogAnalysisPayload payload)
        => FallbackAnalysisReportBuilder.Build(payload, Language);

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
