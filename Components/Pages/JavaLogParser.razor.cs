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
        SelectedFiles.AddRange(args.GetMultipleFiles());
        StatusMessage = SelectedFiles.Count == 0
            ? Language.T("Java 로그 파일을 하나 이상 선택하세요.", "Select one or more Java log files.")
            : Language.T($"파일 {SelectedFiles.Count}개를 선택했습니다.", $"{SelectedFiles.Count} file{(SelectedFiles.Count == 1 ? "" : "s")} selected.");
    }

    private async Task ParseAsync()
    {
        if (!SelectedFiles.Any())
        {
            StatusMessage = Language.T("먼저 Java 로그 파일을 하나 이상 선택하세요.", "Select one or more Java log files first.");
            return;
        }

        IsParsing = true;
        ParsedRows.Clear();
        try
        {
            foreach (var file in SelectedFiles)
            {
                await using var stream = file.OpenReadStream(maxAllowedSize: 250L * 1024 * 1024);
                using var reader = new StreamReader(stream);
                ParsedRows.AddRange(await JavaParser.ParseAsync(reader, file.Name));
            }

            StatusMessage = Language.T(
                $"{SelectedFiles.Count}개 파일에서 {ParsedRows.Count:N0}개 로그 행을 파싱했습니다.",
                $"Parsed {ParsedRows.Count:N0} log lines from {SelectedFiles.Count} file{(SelectedFiles.Count == 1 ? "" : "s")}.");
        }
        catch (Exception ex)
        {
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

    private List<JavaLogEntry> GetFilteredRows()
    {
        IEnumerable<JavaLogEntry> query = ParsedRows;

        if (!string.IsNullOrWhiteSpace(LevelFilter))
        {
            query = query.Where(x => string.Equals(x.Level, LevelFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            var term = SearchText.Trim();
            query = query.Where(x =>
                x.Timestamp.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                x.Level.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                x.Thread.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                x.Logger.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                x.Message.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                x.SourceFile.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        return query.ToList();
    }

    private static List<KeyValuePair<string, int>> GetLevelSummary(List<JavaLogEntry> rows)
        => rows
            .GroupBy(x => string.IsNullOrWhiteSpace(x.Level) ? "UNKNOWN" : x.Level.ToUpperInvariant())
            .Select(g => new KeyValuePair<string, int>(g.Key, g.Count()))
            .OrderByDescending(x => x.Value)
            .ThenBy(x => x.Key)
            .ToList();

    private static List<KeyValuePair<string, int>> GetLoggerSummary(List<JavaLogEntry> rows, int take)
        => rows
            .Where(x => !string.IsNullOrWhiteSpace(x.Logger))
            .GroupBy(x => x.Logger)
            .Select(g => new KeyValuePair<string, int>(g.Key, g.Count()))
            .OrderByDescending(x => x.Value)
            .ThenBy(x => x.Key)
            .Take(take)
            .ToList();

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
