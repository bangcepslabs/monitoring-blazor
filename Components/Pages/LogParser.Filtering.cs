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
    private List<ParsedLogRow> GetFilteredRows()
    {
        if (!FilterDirty)
        {
            return FilteredRows;
        }

        FilteredRows = IisLogQueryService.FilterAndSort(AllRows, BuildFilterCriteria(), Sorts);
        var summary = TableSummaryBuilder.Build(FilteredRows);
        CachedStatusSummary = summary.StatusSummary;
        CachedTopUrls = summary.TopUrls;
        CachedTopIpAccess = summary.TopIpAccess;
        CachedUniqueIpCount = summary.UniqueIpCount;
        CachedUniqueUrlCount = summary.UniqueUrlCount;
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

        _ = _workspaceFilterDebouncer.ScheduleAsync(ApplyWorkspaceFiltersAfterDebounceAsync);
    }

    private async Task ApplyWorkspaceFiltersAfterDebounceAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (IsLoadingWorkspacePage)
            {
                await Task.Delay(50, cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (!IsWorkspaceMode) return;
            ResetPage();
            await RefreshWorkspacePageAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // A more recent edit replaced this pending search.
        }
    }

    private void CancelPendingWorkspaceFilterSearch()
    {
        _workspaceFilterDebouncer.Cancel();
    }

    private async Task RefreshWorkspacePageAsync(CancellationToken cancellationToken = default)
    {
        if (!IsWorkspaceMode || IsLoadingWorkspacePage) return;

        IsLoadingWorkspacePage = true;
        await InvokeAsync(StateHasChanged);
        try
        {
            var criteria = BuildFilterCriteria();
            var workspaceData = await QueryWorkspacePageAsync(WorkspaceId!, criteria, Sorts, CurrentPage, PageSize, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            AppliedWorkspaceCriteria = criteria;
            WorkspaceSummary = workspaceData.Summary;
            WorkspaceFilteredCount = WorkspaceSummary.TotalRows;
            var totalPages = GetTotalPages((int)Math.Min(WorkspaceFilteredCount, int.MaxValue));
            CurrentPage = Math.Clamp(CurrentPage, 1, totalPages);
            if (CurrentPage != workspaceData.Page)
            {
                workspaceData = await QueryWorkspacePageAsync(WorkspaceId!, criteria, Sorts, CurrentPage, PageSize, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
            }
            WorkspacePageRows = workspaceData.Rows;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // A newer filter value replaced this search.
        }
        catch (Exception exception)
        {
            Logger.LogWarning("Full log workspace query failed ({ErrorType}).", exception.GetType().Name);
            UploadMessage = LogParserFeedback.ForFailure(LogParserOperation.WorkspaceQuery, Language);
        }
        finally
        {
            IsLoadingWorkspacePage = false;
            if (!cancellationToken.IsCancellationRequested)
            {
                await InvokeAsync(StateHasChanged);
            }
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
            WorkspacePageRows = await LogWorkspaceStore.GetPageAsync(
                WorkspaceId!,
                AppliedWorkspaceCriteria,
                stableSorts,
                CurrentPage,
                PageSize,
                CancellationToken.None,
                WorkspaceOwnerId);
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

    private async Task<(IisLogWorkspaceSummary Summary, List<ParsedLogRow> Rows, int Page)> QueryWorkspacePageAsync(
        string workspaceId,
        IisLogFilterCriteria criteria,
        IReadOnlyList<LogRowSort> sorts,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var stableSorts = sorts.Select(sort => new LogRowSort(sort.Column, sort.Ascending)).ToList();
        var requestedPage = Math.Max(1, page);
        var summary = await LogWorkspaceStore.GetSummaryAsync(workspaceId, criteria, cancellationToken, WorkspaceOwnerId);
        var rows = await LogWorkspaceStore.GetPageAsync(workspaceId, criteria, stableSorts, requestedPage, pageSize, cancellationToken, WorkspaceOwnerId);
        return (summary, rows, requestedPage);
    }

    private void ResetPage() => CurrentPage = 1;

    private void SetFilter(
        ref string field,
        string? value,
        int maxLength = IisLogQueryService.MaxFilterTextLength,
        bool resetPage = true)
    {
        var normalized = value ?? string.Empty;
        field = normalized.Length <= maxLength ? normalized : normalized[..maxLength];
        FilterDirty = true;
        if (resetPage)
        {
            ResetPage();
        }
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

    private string? SortAriaValue(string column)
    {
        if (Sorts.Count == 0 || Sorts[0].Column != column)
        {
            return null;
        }

        return Sorts[0].Ascending ? "ascending" : "descending";
    }

    private string SortDirectionLabel(string column)
    {
        var existing = Sorts.FirstOrDefault(x => x.Column == column);
        if (existing is null)
        {
            return Language.T("정렬되지 않음", "Not sorted");
        }

        return existing.Ascending
            ? Language.T("오름차순 정렬", "Sorted ascending")
            : Language.T("내림차순 정렬", "Sorted descending");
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
}
