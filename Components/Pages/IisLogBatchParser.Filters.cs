using Microsoft.AspNetCore.Components;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class IisLogBatchParser
{
    private async Task ApplyFiltersAsync()
    {
        if (WorkspaceId is null || IsBusy) return;
        CancelPendingFilterSearch();
        CurrentPage = 1;
        AppliedCriteria = BuildCriteria();
        await LoadSummaryAndPageAsync(1);
    }

    private void QueueFilterSearch()
    {
        if (WorkspaceId is null || IsUploading || IsSaving) return;

        _ = FilterDebouncer.ScheduleAsync(ApplyFiltersAfterDebounceAsync, LifetimeCts.Token);
    }

    private async Task ApplyFiltersAfterDebounceAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (IsLoadingQuery)
            {
                await Task.Delay(50, cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (WorkspaceId is null) return;
            CurrentPage = 1;
            AppliedCriteria = BuildCriteria();
            await LoadSummaryAndPageAsync(1);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // A newer keystroke replaced this pending search.
        }
    }

    private void CancelPendingFilterSearch()
    {
        FilterDebouncer.Cancel();
    }

    private async Task LoadSummaryAndPageAsync(int page)
    {
        if (WorkspaceId is null || IsBusy) return;
        IsLoadingQuery = true;
        IsError = false;
        Message = null;
        CurrentPage = Math.Max(1, page);
        await InvokeAsync(StateHasChanged);
        try
        {
            var data = await QuerySummaryAndPageAsync(WorkspaceId, AppliedCriteria, CurrentPage, LifetimeCts.Token);
            ApplyQueryData(data);
        }
        catch (OperationCanceledException)
        {
            SetMessage(Language.T("조회가 취소되었습니다.", "Query was cancelled."), true);
        }
        catch (Exception exception)
        {
            Logger.LogWarning("Batch log workspace query failed ({ErrorType}).", exception.GetType().Name);
            SetMessage(LogParserFeedback.ForFailure(LogParserOperation.WorkspaceQuery, Language), true);
        }
        finally
        {
            IsLoadingQuery = false;
            await InvokeAsync(StateHasChanged);
        }
    }

    private async Task LoadPageOnlyAsync(int page)
    {
        if (WorkspaceId is null || IsBusy) return;
        CurrentPage = Math.Clamp(page, 1, TotalPages);
        IsLoadingQuery = true;
        IsError = false;
        Message = null;
        await InvokeAsync(StateHasChanged);
        try
        {
            var stableSorts = Sorts.Select(sort => new LogRowSort(sort.Column, sort.Ascending)).ToList();
            PageRows = await WorkspaceStore.GetPageAsync(
                WorkspaceId,
                AppliedCriteria,
                stableSorts,
                CurrentPage,
                PageSize,
                LifetimeCts.Token,
                WorkspaceOwnerId);
        }
        catch (OperationCanceledException)
        {
            SetMessage(Language.T("페이지 조회가 취소되었습니다.", "Page query was cancelled."), true);
        }
        catch (Exception exception)
        {
            Logger.LogWarning("Batch log workspace page load failed ({ErrorType}).", exception.GetType().Name);
            SetMessage(LogParserFeedback.ForFailure(LogParserOperation.WorkspaceQuery, Language), true);
        }
        finally
        {
            IsLoadingQuery = false;
            await InvokeAsync(StateHasChanged);
        }
    }

    private async Task<(IisLogWorkspaceSummary Summary, List<ParsedLogRow> Rows)> QuerySummaryAndPageAsync(
        string workspaceId,
        IisLogFilterCriteria criteria,
        int page,
        CancellationToken cancellationToken)
    {
        var stableSorts = Sorts.Select(sort => new LogRowSort(sort.Column, sort.Ascending)).ToList();
        var summaryTask = WorkspaceStore.GetSummaryAsync(workspaceId, criteria, cancellationToken, WorkspaceOwnerId);
        var rowsTask = WorkspaceStore.GetPageAsync(workspaceId, criteria, stableSorts, page, PageSize, cancellationToken, WorkspaceOwnerId);
        await Task.WhenAll(summaryTask, rowsTask);
        return (await summaryTask, await rowsTask);
    }

    private void ApplyQueryData((IisLogWorkspaceSummary Summary, List<ParsedLogRow> Rows) data)
    {
        Summary = data.Summary;
        WorkspaceFilteredCount = Summary.TotalRows;
        CurrentPage = Math.Clamp(CurrentPage, 1, TotalPages);
        PageRows = data.Rows;
    }

    private IisLogFilterCriteria BuildCriteria() => new()
    {
        StatusGroup = StatusGroup,
        Date = DateFilter,
        Time = TimeFilter,
        Ip = IpFilter,
        Method = MethodFilter,
        Uri = UriFilter,
        Status = StatusFilter,
        Referrer = ReferrerFilter,
        UserAgent = UserAgentFilter,
        TextQuery = TextQuery
    };

    private async Task ChangePageSizeAsync(ChangeEventArgs args)
    {
        if (int.TryParse(args.Value?.ToString(), out var pageSize))
        {
            PageSize = Math.Clamp(pageSize, 25, 250);
            await LoadPageOnlyAsync(1);
        }
    }

    private Task GoToPageAsync(int page) => LoadPageOnlyAsync(page);

    private async Task SortBy(string column)
    {
        var existing = Sorts.FirstOrDefault(sort => sort.Column == column);
        if (existing is null) Sorts.Insert(0, new LogRowSort(column, true));
        else existing.Ascending = !existing.Ascending;
        await LoadPageOnlyAsync(CurrentPage);
    }

    private string SortMark(string column)
    {
        var sort = Sorts.FirstOrDefault(item => item.Column == column);
        return sort is null ? string.Empty : sort.Ascending ? "▲" : "▼";
    }

    private string? SortAriaSort(string column)
    {
        var primarySort = Sorts.FirstOrDefault();
        return primarySort?.Column == column
            ? primarySort.Ascending ? "ascending" : "descending"
            : null;
    }

    private string SortAccessibilityLabel(string column, string columnName)
    {
        var sort = Sorts.FirstOrDefault(item => item.Column == column);
        return sort switch
        {
            null => Language.T($"{columnName} 오름차순 정렬", $"Sort by {columnName} ascending"),
            { Ascending: true } => Language.T($"{columnName} 오름차순 정렬됨. 누르면 내림차순으로 변경", $"{columnName} sorted ascending. Activate to sort descending"),
            _ => Language.T($"{columnName} 내림차순 정렬됨. 누르면 오름차순으로 변경", $"{columnName} sorted descending. Activate to sort ascending")
        };
    }
}
