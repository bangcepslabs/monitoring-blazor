using Microsoft.AspNetCore.Components.Forms;
using Monitoring.Blazor.Models;
using Monitoring.Blazor.Services;

namespace Monitoring.Blazor.Components.Pages;

public partial class JavaLogParser
{
    private const int MaxSearchLength = 200;
    private readonly List<IBrowserFile> SelectedFiles = [];
    private readonly List<JavaLogEntry> ParsedRows = [];
    private readonly AsyncDebouncer _summaryDebouncer = new(TimeSpan.FromMilliseconds(250));
    private JavaLogViewSummary Summary { get; set; } = JavaLogViewSummaryBuilder.Build([], null, null, 8, 500);
    private string? StatusMessage { get; set; }
    private bool StatusMessageIsError { get; set; }
    private bool IsSummaryUpdating { get; set; }
    private string LevelFilter { get; set; } = string.Empty;
    private string _searchText = string.Empty;
    private string SearchText
    {
        get => _searchText;
        set => _searchText = string.IsNullOrEmpty(value) || value.Length <= MaxSearchLength
            ? value ?? string.Empty
            : value[..MaxSearchLength];
    }
    private bool IsParsing { get; set; }
    private CancellationTokenSource? _parseCancellation;

    private void HandleFiles(InputFileChangeEventArgs args)
    {
        SelectedFiles.Clear();
        if (JavaLogUploadPolicy.ValidateFileCount(args.FileCount) == JavaLogUploadFailure.TooManyFiles)
        {
            SetStatusMessage(Language.T(
                $"한 번에 최대 {JavaLogUploadPolicy.MaxFiles}개 파일까지 선택할 수 있습니다.",
                $"Select no more than {JavaLogUploadPolicy.MaxFiles} files at a time."), isError: true);
            return;
        }

        var files = args.GetMultipleFiles(JavaLogUploadPolicy.MaxFiles);
        if (JavaLogUploadPolicy.ValidateTotalBytes(files.Select(file => file.Size).ToList()) == JavaLogUploadFailure.TotalSizeExceeded)
        {
            SetStatusMessage(Language.T(
                $"선택한 파일의 전체 크기는 {FormatBytes(JavaLogUploadPolicy.MaxTotalBytes)} 이하여야 합니다.",
                $"The selected files must total no more than {FormatBytes(JavaLogUploadPolicy.MaxTotalBytes)}."), isError: true);
            return;
        }

        SelectedFiles.AddRange(files);
        SetStatusMessage(SelectedFiles.Count == 0
            ? Language.T("Java 로그 파일을 하나 이상 선택하세요.", "Select one or more Java log files.")
            : Language.T($"파일 {SelectedFiles.Count}개를 선택했습니다.", $"{SelectedFiles.Count} file{(SelectedFiles.Count == 1 ? "" : "s")} selected."),
            isError: SelectedFiles.Count == 0);
    }

    private static string FormatBytes(long bytes)
        => $"{bytes / (1024d * 1024):0.#} MiB";

    private async Task ParseAsync()
    {
        if (!SelectedFiles.Any())
        {
            SetStatusMessage(Language.T("먼저 Java 로그 파일을 하나 이상 선택하세요.", "Select one or more Java log files first."), isError: true);
            return;
        }

        _summaryDebouncer.Cancel();
        IsSummaryUpdating = false;
        IsParsing = true;
        using var parseCancellation = new CancellationTokenSource();
        _parseCancellation = parseCancellation;
        SetStatusMessage(Language.T("Java 로그를 파싱하고 있습니다.", "Parsing Java logs."));
        ParsedRows.Clear();
        RefreshSummary();
        var byteBudget = new JavaLogUploadByteBudget(JavaLogUploadPolicy.MaxTotalBytes);
        try
        {
            foreach (var file in SelectedFiles)
            {
                parseCancellation.Token.ThrowIfCancellationRequested();
                var fileStream = file.OpenReadStream(
                    maxAllowedSize: JavaLogUploadPolicy.MaxFileBytes,
                    cancellationToken: parseCancellation.Token);
                await using var stream = byteBudget.Wrap(fileStream);
                using var reader = new StreamReader(stream);
                var remainingEntryCount = JavaLogParserService.MaxParsedEntries - ParsedRows.Count;
                ParsedRows.AddRange(await JavaParser.ParseAsync(
                    reader,
                    file.Name,
                    remainingEntryCount,
                    parseCancellation.Token));
            }

            SetStatusMessage(Language.T(
                $"{SelectedFiles.Count}개 파일에서 {ParsedRows.Count:N0}개 로그 행을 파싱했습니다.",
                $"Parsed {ParsedRows.Count:N0} log lines from {SelectedFiles.Count} file{(SelectedFiles.Count == 1 ? "" : "s")}."));
            RefreshSummary();
        }
        catch (JavaLogUploadSizeExceededException)
        {
            ParsedRows.Clear();
            RefreshSummary();
            SetStatusMessage(Language.T(
                $"선택한 파일의 전체 크기는 {FormatBytes(JavaLogUploadPolicy.MaxTotalBytes)} 이하여야 합니다.",
                $"The selected files must total no more than {FormatBytes(JavaLogUploadPolicy.MaxTotalBytes)}."), isError: true);
        }
        catch (TextLineLimitExceededException exception)
        {
            ParsedRows.Clear();
            RefreshSummary();
            SetStatusMessage(Language.T(
                $"로그 한 줄이 {exception.Limit:N0}자 제한을 초과했습니다.",
                $"A log line exceeds the {exception.Limit:N0}-character limit."), isError: true);
        }
        catch (JavaLogEntryLimitExceededException exception)
        {
            ParsedRows.Clear();
            RefreshSummary();
            SetStatusMessage(Language.T(
                $"파싱 결과가 최대 {exception.Limit:N0}개 이벤트를 초과했습니다. 파일을 나눠 다시 시도해 주세요.",
                $"The parsed result exceeds {exception.Limit:N0} entries. Split the files and try again."), isError: true);
        }
        catch (JavaLogMessageLimitExceededException exception)
        {
            ParsedRows.Clear();
            RefreshSummary();
            SetStatusMessage(Language.T(
                $"하나의 로그 메시지가 {exception.Limit:N0}자 제한을 초과했습니다.",
                $"A log event message exceeds the {exception.Limit:N0}-character limit."), isError: true);
        }
        catch (OperationCanceledException) when (parseCancellation.IsCancellationRequested)
        {
            // The page is being disposed; stop the browser stream without updating UI state.
        }
        catch (Exception ex)
        {
            ParsedRows.Clear();
            RefreshSummary();
            Logger.LogWarning("Java log read failed ({ErrorType}).", ex.GetType().Name);
            SetStatusMessage(PageOperationFeedback.For(PageOperation.JavaLogRead, Language), isError: true);
        }
        finally
        {
            if (ReferenceEquals(_parseCancellation, parseCancellation))
            {
                _parseCancellation = null;
            }
            IsParsing = false;
        }
    }

    private Task ClearAsync()
    {
        _summaryDebouncer.Cancel();
        IsSummaryUpdating = false;
        SelectedFiles.Clear();
        ParsedRows.Clear();
        SetStatusMessage(null);
        LevelFilter = string.Empty;
        SearchText = string.Empty;
        RefreshSummary();
        return Task.CompletedTask;
    }

    private void QueueSummaryUpdate()
    {
        if (ParsedRows.Count == 0)
        {
            _summaryDebouncer.Cancel();
            IsSummaryUpdating = false;
            RefreshSummary();
            return;
        }

        IsSummaryUpdating = true;
        _ = DebounceSummaryUpdateAsync();
    }

    private async Task DebounceSummaryUpdateAsync()
    {
        try
        {
            await _summaryDebouncer.ScheduleAsync(ApplySummaryUpdateAsync);
        }
        catch (OperationCanceledException)
        {
            // A newer filter value replaced this pending summary update.
        }
    }

    private async Task ApplySummaryUpdateAsync(CancellationToken cancellationToken)
    {
        try
        {
            await InvokeAsync(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                RefreshSummary();
                IsSummaryUpdating = false;
                StateHasChanged();
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // A newer search value replaced this pending summary update.
        }
    }

    private void RefreshSummary()
        => Summary = JavaLogViewSummaryBuilder.Build(ParsedRows, LevelFilter, SearchText, 8, 500);

    private void SetStatusMessage(string? message, bool isError = false)
    {
        StatusMessage = message;
        StatusMessageIsError = isError;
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

    public void Dispose()
    {
        _parseCancellation?.Cancel();
        _summaryDebouncer.Dispose();
    }
}
