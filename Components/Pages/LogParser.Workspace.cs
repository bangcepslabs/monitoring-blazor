using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class LogParser
{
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
}
