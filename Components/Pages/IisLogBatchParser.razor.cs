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
