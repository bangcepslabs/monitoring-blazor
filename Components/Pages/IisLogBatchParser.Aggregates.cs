using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class IisLogBatchParser
{
    private async Task SaveAggregatesAsync()
    {
        if (TotalRows == 0 || WorkspaceId is null || IsBusy) return;
        IsSaving = true;
        SaveProgress = 0;
        IsError = false;
        Message = null;
        SaveStage = Language.T("날짜/IP 집계 그룹 수 계산 중", "Counting date/IP aggregate groups");
        await InvokeAsync(StateHasChanged);
        var operationCts = CancellationTokenSource.CreateLinkedTokenSource(LifetimeCts.Token);
        SaveCts = operationCts;
        try
        {
            var workspaceId = WorkspaceId;
            var serverName = string.IsNullOrWhiteSpace(ServerName) ? "unknown" : ServerName.Trim();
            var nowUtc = DateTime.UtcNow;
            var totalGroups = await WorkspaceStore.GetAggregateGroupCountAsync(workspaceId, operationCts.Token, WorkspaceOwnerId);
            SaveStage = Language.T($"{totalGroups:N0}개 집계 그룹을 500개씩 저장 중", $"Saving {totalGroups:N0} groups in batches of 500");
            await InvokeAsync(StateHasChanged);
            await using var db = await DbFactory.CreateDbContextAsync(operationCts.Token);
            var savedCount = await LogIpDailyStatsPersistenceService.AddAggregatesInBatchesAsync(
                db,
                serverName,
                WorkspaceStore.ReadAggregateBatchesAsync(workspaceId, 500, operationCts.Token, WorkspaceOwnerId),
                totalGroups,
                nowUtc,
                async (index, total) =>
                {
                    SaveStage = Language.T($"집계 저장 {index:N0}/{total:N0}", $"Saving aggregate {index:N0}/{total:N0}");
                    SaveProgress = total == 0 ? 100 : index * 100d / total;
                    await InvokeAsync(StateHasChanged);
                },
                operationCts.Token);
            SaveProgress = 100;
            SetMessage(Language.T($"{savedCount:N0}개 일별 IP 집계를 저장했습니다. 원본 로그 행은 저장하지 않았습니다.", $"Saved {savedCount:N0} daily IP aggregates. Raw log rows were not stored."), false);
        }
        catch (OperationCanceledException)
        {
            SetMessage(Language.T("집계 저장이 취소되었습니다.", "Aggregate save was cancelled."), true);
        }
        catch (Exception exception)
        {
            Logger.LogWarning("Batch log aggregate save failed ({ErrorType}).", exception.GetType().Name);
            SetMessage(LogParserFeedback.ForFailure(LogParserOperation.SaveAggregates, Language), true);
        }
        finally
        {
            IsSaving = false;
            if (ReferenceEquals(SaveCts, operationCts)) SaveCts = null;
            operationCts.Dispose();
            await InvokeAsync(StateHasChanged);
        }
    }

    private void DownloadCsv()
    {
        if (WorkspaceId is null || IsBusy) return;
        var values = new Dictionary<string, string>
        {
            ["statusGroup"] = AppliedCriteria.StatusGroup,
            ["date"] = AppliedCriteria.Date,
            ["time"] = AppliedCriteria.Time,
            ["ip"] = AppliedCriteria.Ip,
            ["method"] = AppliedCriteria.Method,
            ["uri"] = AppliedCriteria.Uri,
            ["status"] = AppliedCriteria.Status,
            ["referrer"] = AppliedCriteria.Referrer,
            ["userAgent"] = AppliedCriteria.UserAgent,
            ["textQuery"] = AppliedCriteria.TextQuery,
            ["sorts"] = string.Join(',', Sorts.Select(sort => $"{sort.Column}:{(sort.Ascending ? "asc" : "desc")}"))
        };
        var query = string.Join('&', values.Select(pair => $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));
        var url = new Uri(new Uri(Navigation.BaseUri), $"api/log-parser/workspaces/{WorkspaceId}/export?{query}");
        Navigation.NavigateTo(url.ToString(), forceLoad: true);
    }
}
