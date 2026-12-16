using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class IisLogBatchParser
{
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
}
