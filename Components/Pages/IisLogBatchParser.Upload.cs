using Microsoft.AspNetCore.Components.Forms;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class IisLogBatchParser
{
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
}
