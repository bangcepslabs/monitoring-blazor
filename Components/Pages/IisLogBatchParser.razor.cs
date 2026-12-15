using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.EntityFrameworkCore;
using Microsoft.JSInterop;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class IisLogBatchParser
{
    private const int MaxFiles = 35;
    private const long MaxBytes = 3L * 1024 * 1024 * 1024;

    [SupplyParameterFromQuery(Name = "workspaceId")]
    public string? WorkspaceIdQuery { get; set; }

    private readonly List<LogRowSort> Sorts = [new(nameof(ParsedLogRow.Date), true), new(nameof(ParsedLogRow.Time), true)];
    private readonly CancellationTokenSource LifetimeCts = new();
    private IJSObjectReference? _logParserColumnsModule;
    private string? _columnWidthsWorkspaceId;
    private CancellationTokenSource? UploadCts;
    private CancellationTokenSource? SaveCts;
    private readonly AsyncDebouncer FilterDebouncer = new(TimeSpan.FromMilliseconds(FilterDebounceMilliseconds));
    private List<IBrowserFile> SelectedFiles = [];
    private List<ParsedLogRow> PageRows = [];
    private IisLogWorkspaceSummary Summary = new(0, 0, 0, [], [], []);
    private IisLogFilterCriteria AppliedCriteria = new();
    private string? WorkspaceId;
    private string? LoadedWorkspaceId;
    private string? WorkspaceOwnerId;
    private string? Message;
    private string ServerName = "HOST-01";
    private string StatusGroup = string.Empty;
    private string DateFilter = string.Empty;
    private string TimeFilter = string.Empty;
    private string IpFilter = string.Empty;
    private string MethodFilter = string.Empty;
    private string UriFilter = string.Empty;
    private string StatusFilter = string.Empty;
    private string ReferrerFilter = string.Empty;
    private string UserAgentFilter = string.Empty;
    private string TextQuery = string.Empty;
    private string Stage = string.Empty;
    private string SaveStage = string.Empty;
    private double Progress;
    private double SaveProgress;
    private long TotalRows;
    private long WorkspaceFilteredCount;
    private long SelectedBytes;
    private int CurrentPage = 1;
    private int PageSize = 50;
    private bool IsUploading;
    private bool IsLoadingQuery;
    private bool IsSaving;
    private bool IsError;
    private const int FilterDebounceMilliseconds = 350;
    private bool IsBusy => IsUploading || IsLoadingQuery || IsSaving;
    private int TotalPages => Math.Max(1, (int)Math.Min(int.MaxValue, Math.Ceiling(WorkspaceFilteredCount / (double)PageSize)));
    private long PageStart => WorkspaceFilteredCount == 0 ? 0 : ((long)CurrentPage - 1) * PageSize + 1;
    private long PageEnd => Math.Min((long)CurrentPage * PageSize, WorkspaceFilteredCount);

    protected override async Task OnParametersSetAsync()
    {
        WorkspaceOwnerId ??= (await AuthenticationStateProvider.GetAuthenticationStateAsync())
            .User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrWhiteSpace(WorkspaceIdQuery) || WorkspaceIdQuery == LoadedWorkspaceId) return;
        if (!await WorkspaceStore.CanAccessAsync(WorkspaceIdQuery, WorkspaceOwnerId, LifetimeCts.Token))
        {
            IsError = true;
            Message = Language.T("임시 작업공간을 찾을 수 없습니다. 만료되었거나 이미 삭제되었습니다.", "Workspace not found. It may have expired or been deleted.");
            return;
        }

        WorkspaceId = LoadedWorkspaceId = WorkspaceIdQuery;
        await ApplyFiltersAsync();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (WorkspaceId is null)
        {
            _columnWidthsWorkspaceId = null;
            return;
        }

        if (IsUploading || _columnWidthsWorkspaceId == WorkspaceId)
        {
            return;
        }

        _logParserColumnsModule ??= await JS.InvokeAsync<IJSObjectReference>("import", "./js/log-parser-columns.js");
        await JS.InvokeVoidAsync("logParserColumns.init", "#batch-log-entries-grid", "logParser.batchColumns");
        _columnWidthsWorkspaceId = WorkspaceId;
    }

    private async Task ResetColumnWidthsAsync()
    {
        await JS.InvokeVoidAsync("logParserColumns.reset", "#batch-log-entries-grid", "logParser.batchColumns");
    }

    private async Task HandleFilesAsync(InputFileChangeEventArgs args)
    {
        if (args.FileCount > MaxFiles)
        {
            SetMessage(Language.T($"최대 {MaxFiles}개까지 선택할 수 있습니다.", $"Select no more than {MaxFiles} files."), true);
            return;
        }

        var files = args.GetMultipleFiles(MaxFiles).ToList();
        var totalBytes = files.Sum(file => (long)file.Size);
        if (totalBytes > MaxBytes)
        {
            SetMessage(Language.T($"선택한 파일은 {FormatBytes(totalBytes)}입니다. 전체 한도는 3GiB입니다.", $"Selected files total {FormatBytes(totalBytes)}. The batch limit is 3 GiB."), true);
            return;
        }

        if (!await TryClearWorkspaceAsync())
        {
            return;
        }

        SelectedFiles = files;
        SelectedBytes = totalBytes;
        await ParseFilesAsync();
    }

    private async Task ParseFilesAsync()
    {
        if (SelectedFiles.Count == 0 || IsBusy) return;
        IsUploading = true;
        IsError = false;
        Message = null;
        Progress = 0;
        Stage = Language.T("업로드 준비 중", "Preparing upload");
        await InvokeAsync(StateHasChanged);
        var operationCts = CancellationTokenSource.CreateLinkedTokenSource(LifetimeCts.Token);
        UploadCts = operationCts;

        try
        {
            var result = await PreviewService.ParseFilesAsync(
                SelectedFiles,
                MaxBytes,
                DateTime.UtcNow,
                async (stage, progress) =>
                {
                    Stage = stage;
                    Progress = progress;
                    await InvokeAsync(StateHasChanged);
                },
                operationCts.Token,
                retainPreviewRows: false,
                retainAggregates: false,
                createWorkspaceOnlyWhenTruncated: false,
                ownerId: WorkspaceOwnerId!);

            WorkspaceId = LoadedWorkspaceId = result.WorkspaceId;
            TotalRows = result.TotalRows;
            Stage = Language.T("전체 로그 요약 계산 중", "Calculating full-dataset summary");
            Progress = 96;
            await InvokeAsync(StateHasChanged);
            AppliedCriteria = BuildCriteria();
            var data = await QuerySummaryAndPageAsync(WorkspaceId, AppliedCriteria, 1, LifetimeCts.Token);
            ApplyQueryData(data);
            Progress = 100;
            Message = Language.T($"{TotalRows:N0}행 처리가 완료되었습니다.", $"Processed {TotalRows:N0} rows.");
        }
        catch (OperationCanceledException)
        {
            SetMessage(Language.T("처리가 취소되었습니다.", "Processing was cancelled."), true);
        }
        catch (Exception exception)
        {
            Logger.LogWarning("Batch log preview failed ({ErrorType}).", exception.GetType().Name);
            SetMessage(LogParserFeedback.PreviewFailure(exception, Language), true);
        }
        finally
        {
            IsUploading = false;
            if (ReferenceEquals(UploadCts, operationCts)) UploadCts = null;
            operationCts.Dispose();
            await InvokeAsync(StateHasChanged);
        }
    }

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

    private async Task ClearWorkspaceAsync()
    {
        await TryClearWorkspaceAsync();
    }

    private async Task<bool> TryClearWorkspaceAsync()
    {
        CancelPendingFilterSearch();
        var oldId = WorkspaceId;
        try
        {
            await WorkspaceStore.DeleteAsync(oldId, ownerId: WorkspaceOwnerId);
        }
        catch (Exception exception)
        {
            Logger.LogWarning("Batch log workspace clear failed ({ErrorType}).", exception.GetType().Name);
            SetMessage(
                Language.T("작업공간을 초기화하지 못했습니다. 기존 데이터는 화면에 유지됩니다.", "Could not clear the workspace. Existing data remains available."),
                true);
            await InvokeAsync(StateHasChanged);
            return false;
        }

        WorkspaceId = null;
        LoadedWorkspaceId = null;
        SelectedFiles = [];
        SelectedBytes = 0;
        PageRows = [];
        Summary = new IisLogWorkspaceSummary(0, 0, 0, [], [], []);
        AppliedCriteria = new IisLogFilterCriteria();
        WorkspaceFilteredCount = TotalRows = 0;
        CurrentPage = 1;
        ClearFilterValues();
        Message = null;
        IsError = false;
        if (!string.IsNullOrWhiteSpace(WorkspaceIdQuery)) Navigation.NavigateTo("/log-parser/batch", replace: true);
        return true;
    }

    private async Task ClearFiltersAsync()
    {
        ClearFilterValues();
        await ApplyFiltersAsync();
    }

    private void ClearFilterValues()
    {
        StatusGroup = DateFilter = TimeFilter = IpFilter = MethodFilter = UriFilter = StatusFilter = ReferrerFilter = UserAgentFilter = TextQuery = string.Empty;
    }

    private async Task CancelCurrentOperationAsync()
    {
        if (IsUploading && UploadCts is not null) await UploadCts.CancelAsync();
        if (IsSaving && SaveCts is not null) await SaveCts.CancelAsync();
    }

    private void SetMessage(string message, bool isError)
    {
        Message = message;
        IsError = isError;
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var value = (double)bytes;
        var index = 0;
        while (value >= 1024 && index < units.Length - 1) { value /= 1024; index++; }
        return $"{value:0.##} {units[index]}";
    }

    public async ValueTask DisposeAsync()
    {
        CancelPendingFilterSearch();
        FilterDebouncer.Dispose();
        LifetimeCts.Cancel();
        UploadCts?.Cancel();
        SaveCts?.Cancel();
        LifetimeCts.Dispose();
        if (_logParserColumnsModule is not null)
        {
            try
            {
                await _logParserColumnsModule.DisposeAsync();
            }
            catch (JSDisconnectedException)
            {
            }
        }
    }
}
