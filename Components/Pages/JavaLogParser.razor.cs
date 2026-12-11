using Microsoft.AspNetCore.Components.Forms;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class JavaLogParser
{
    private readonly List<IBrowserFile> SelectedFiles = [];
    private readonly List<JavaLogEntry> ParsedRows = [];
    private string? StatusMessage { get; set; }
    private string LevelFilter { get; set; } = string.Empty;
    private string SearchText { get; set; } = string.Empty;
    private bool IsParsing { get; set; }

    private void HandleFiles(InputFileChangeEventArgs args)
    {
        SelectedFiles.Clear();
        if (JavaLogUploadPolicy.ValidateFileCount(args.FileCount) == JavaLogUploadFailure.TooManyFiles)
        {
            StatusMessage = Language.T(
                $"한 번에 최대 {JavaLogUploadPolicy.MaxFiles}개 파일까지 선택할 수 있습니다.",
                $"Select no more than {JavaLogUploadPolicy.MaxFiles} files at a time.");
            return;
        }

        var files = args.GetMultipleFiles(JavaLogUploadPolicy.MaxFiles);
        if (JavaLogUploadPolicy.ValidateTotalBytes(files.Select(file => file.Size).ToList()) == JavaLogUploadFailure.TotalSizeExceeded)
        {
            StatusMessage = Language.T(
                $"선택한 파일의 전체 크기는 {FormatBytes(JavaLogUploadPolicy.MaxTotalBytes)} 이하여야 합니다.",
                $"The selected files must total no more than {FormatBytes(JavaLogUploadPolicy.MaxTotalBytes)}.");
            return;
        }

        SelectedFiles.AddRange(files);
        StatusMessage = SelectedFiles.Count == 0
            ? Language.T("Java 로그 파일을 하나 이상 선택하세요.", "Select one or more Java log files.")
            : Language.T($"파일 {SelectedFiles.Count}개를 선택했습니다.", $"{SelectedFiles.Count} file{(SelectedFiles.Count == 1 ? "" : "s")} selected.");
    }

    private static string FormatBytes(long bytes)
        => $"{bytes / (1024d * 1024):0.#} MiB";

    private async Task ParseAsync()
    {
        if (!SelectedFiles.Any())
        {
            StatusMessage = Language.T("먼저 Java 로그 파일을 하나 이상 선택하세요.", "Select one or more Java log files first.");
            return;
        }

        IsParsing = true;
        ParsedRows.Clear();
        var byteBudget = new JavaLogUploadByteBudget(JavaLogUploadPolicy.MaxTotalBytes);
        try
        {
            foreach (var file in SelectedFiles)
            {
                var fileStream = file.OpenReadStream(maxAllowedSize: JavaLogUploadPolicy.MaxFileBytes);
                await using var stream = byteBudget.Wrap(fileStream);
                using var reader = new StreamReader(stream);
                ParsedRows.AddRange(await JavaParser.ParseAsync(reader, file.Name));
            }

            StatusMessage = Language.T(
                $"{SelectedFiles.Count}개 파일에서 {ParsedRows.Count:N0}개 로그 행을 파싱했습니다.",
                $"Parsed {ParsedRows.Count:N0} log lines from {SelectedFiles.Count} file{(SelectedFiles.Count == 1 ? "" : "s")}.");
        }
        catch (JavaLogUploadSizeExceededException)
        {
            ParsedRows.Clear();
            StatusMessage = Language.T(
                $"선택한 파일의 전체 크기는 {FormatBytes(JavaLogUploadPolicy.MaxTotalBytes)} 이하여야 합니다.",
                $"The selected files must total no more than {FormatBytes(JavaLogUploadPolicy.MaxTotalBytes)}.");
        }
        catch (Exception ex)
        {
            ParsedRows.Clear();
            Logger.LogWarning("Java log read failed ({ErrorType}).", ex.GetType().Name);
            StatusMessage = PageOperationFeedback.For(PageOperation.JavaLogRead, Language);
        }
        finally
        {
            IsParsing = false;
        }
    }

    private Task ClearAsync()
    {
        SelectedFiles.Clear();
        ParsedRows.Clear();
        StatusMessage = null;
        LevelFilter = string.Empty;
        SearchText = string.Empty;
        return Task.CompletedTask;
    }

    private static string GetLevelBadgeClass(string? level)
    {
        return (level ?? string.Empty).ToUpperInvariant() switch
        {
            "ERROR" or "FATAL" => "text-bg-danger",
            "WARN" => "text-bg-warning",
            "DEBUG" => "text-bg-secondary",
            "TRACE" => "text-bg-dark",
            _ => "text-bg-info"
        };
    }
}
