using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Monitoring.Blazor.Models;

namespace Monitoring.Blazor.Services;

public sealed class LogAutoImportService(
    IConfiguration configuration,
    RuntimeSettingsRepository runtimeSettingsRepository,
    IDbContextFactory<MonitoringDbContext> dbFactory,
    ILogger<LogAutoImportService> logger)
{
    private readonly SemaphoreSlim _runGate = new(1, 1);

    public async Task<string> RunOnceAsync(CancellationToken ct)
    {
        await _runGate.WaitAsync(ct);
        try
        {
            return await RunOnceCoreAsync(ct);
        }
        finally
        {
            _runGate.Release();
        }
    }

    private async Task<string> RunOnceCoreAsync(CancellationToken ct)
    {
        var options = LoadLogImportSettings();
        if (!options.Enabled)
        {
            return "Log import is disabled.";
        }

        var validationError = LogImportRuntimeSettingsValidation.Validate(options);
        if (validationError is not null)
        {
            logger.LogWarning("Log import skipped because its runtime settings are invalid: {Reason}", validationError);
            return "Log import skipped because its runtime settings are invalid.";
        }

        if (string.IsNullOrWhiteSpace(options.LogFolder))
        {
            return "Log import skipped. LogFolder not configured.";
        }

        if (string.IsNullOrWhiteSpace(options.StateFilePath))
        {
            return "Log import skipped. StateFilePath not configured.";
        }

        var stateDirectory = Path.GetDirectoryName(options.StateFilePath);
        if (!string.IsNullOrWhiteSpace(stateDirectory))
        {
            Directory.CreateDirectory(stateDirectory);
        }

        var targetDate = DateTime.Today.AddDays(-options.TargetDateOffsetDays);
        var files = new DirectoryInfo(options.LogFolder)
            .EnumerateFiles("*.log", SearchOption.TopDirectoryOnly)
            .Where(file => IisLogFileNameParser.TryGetLogDate(file.Name, out var logDate) && logDate == DateOnly.FromDateTime(targetDate))
            .OrderBy(file => file.Name)
            .ToList();

        if (files.Count == 0)
        {
            return $"No IIS log files matched filename date for {targetDate:yyyy-MM-dd}.";
        }

        var state = LoadState(options.StateFilePath);
        var serverName = string.IsNullOrWhiteSpace(options.ServerName)
            ? Environment.MachineName
            : options.ServerName.Trim();

        var nowUtc = DateTime.UtcNow;
        var importedFiles = 0;
        var changedFiles = 0;
        var aggregateRows = 0L;

        await using var db = await dbFactory.CreateDbContextAsync(ct);

        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();

            var fingerprint = $"{file.Length}:{file.LastWriteTimeUtc.Ticks}";
            if (state.ProcessedFiles.TryGetValue(file.FullName, out var known))
            {
                if (string.Equals(known.Fingerprint, fingerprint, StringComparison.Ordinal))
                {
                    continue;
                }

                changedFiles++;
                logger.LogWarning(
                    "Skipped changed IIS log file {Path}; reimporting it would add duplicate daily aggregates. Reconcile the existing aggregates before importing the revised file.",
                    file.Name);
                continue;
            }

            ImportResult result;
            try
            {
                result = await ImportFileAsync(db, file.FullName, serverName, nowUtc, ct);
            }
            catch (LogAggregateLimitExceededException exception)
            {
                logger.LogWarning(
                    "Skipped IIS log file {Path} because it exceeded the {GroupLimit:N0} date/IP aggregate limit.",
                    file.Name,
                    exception.Limit);
                var importedSummary = importedFiles == 0
                    ? string.Empty
                    : $"Imported {importedFiles} earlier file(s), {aggregateRows:N0} aggregate row(s). ";
                return $"{importedSummary}Skipped {Path.GetFileName(file.FullName)} because it contains too many distinct date/IP groups.";
            }
            catch (TextLineLimitExceededException exception)
            {
                logger.LogWarning(
                    "Skipped IIS log file {Path} because it contains a line longer than {CharacterLimit:N0} characters.",
                    file.Name,
                    exception.Limit);
                var importedSummary = importedFiles == 0
                    ? string.Empty
                    : $"Imported {importedFiles} earlier file(s), {aggregateRows:N0} aggregate row(s). ";
                return $"{importedSummary}Skipped {Path.GetFileName(file.FullName)} because a line exceeds the maximum length.";
            }

            aggregateRows += result.AggregateRows;
            importedFiles++;

            state.ProcessedFiles[file.FullName] = new ProcessedFileState
            {
                Fingerprint = fingerprint,
                ProcessedAtUtc = nowUtc
            };
            SaveState(options.StateFilePath, state);
            logger.LogInformation("Imported IIS log file {Path}", file.Name);
        }

        if (importedFiles == 0 && changedFiles == 0)
        {
            return $"No new IIS log files to import for {targetDate:yyyy-MM-dd}.";
        }

        var summary = importedFiles == 0
            ? "Imported 0 new files."
            : $"Imported {importedFiles} file(s), {aggregateRows:N0} aggregate row(s).";
        return changedFiles == 0
            ? summary
            : $"{summary} Skipped {changedFiles} changed file(s) to prevent duplicate aggregates; reconcile existing daily data before importing revised files.";
    }

    public TimeSpan GetDelayToNextRun()
    {
        var now = DateTime.Now;
        var options = LoadLogImportSettings();
        if (options.RunHour is < 0 or > 23 || options.RunMinute is < 0 or > 59)
        {
            return TimeSpan.FromMinutes(15);
        }

        var next = new DateTime(now.Year, now.Month, now.Day, options.RunHour, options.RunMinute, 0);
        if (now >= next)
        {
            next = next.AddDays(1);
        }

        return next - now;
    }

    private async Task<ImportResult> ImportFileAsync(
        MonitoringDbContext db,
        string fullPath,
        string serverName,
        DateTime nowUtc,
        CancellationToken ct)
    {
        const int batchSize = 2000;
        var bufferLines = new List<string>(batchSize);
        var aggregateMap = new Dictionary<(DateOnly LogDate, string Ip), LogIpAggregate>();
        await using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        string[]? fieldOrder = null;

        await foreach (var line in BoundedTextLineReader.ReadLinesAsync(reader, BoundedTextLineReader.DefaultMaxLineCharacters, ct))
        {
            bufferLines.Add(line);
            if (bufferLines.Count < batchSize)
            {
                continue;
            }

            FlushBatch(bufferLines, nowUtc, aggregateMap, ref fieldOrder);
            bufferLines.Clear();
        }

        if (bufferLines.Count > 0)
        {
            FlushBatch(bufferLines, nowUtc, aggregateMap, ref fieldOrder);
            bufferLines.Clear();
        }

        await LogIpDailyStatsPersistenceService.AddAggregatesAsync(
            db,
            serverName,
            aggregateMap.Values,
            nowUtc,
            cancellationToken: ct);
        db.ChangeTracker.Clear();

        return new ImportResult(aggregateMap.Count);
    }

    private static void FlushBatch(
        List<string> bufferLines,
        DateTime nowUtc,
        Dictionary<(DateOnly LogDate, string Ip), LogIpAggregate> aggregateMap,
        ref string[]? fieldOrder)
    {
        var parsed = ApacheLogParser.ParseLines(bufferLines, ref fieldOrder);
        IisLogAggregationService.AddRows(aggregateMap, parsed, nowUtc);
    }

    private LogImportRuntimeSettings LoadLogImportSettings()
    {
        var fallback = configuration.GetSection("Monitoring:LogImport").Get<LogImportRuntimeSettings>() ?? new LogImportRuntimeSettings();
        return runtimeSettingsRepository.LoadLogImport(fallback);
    }

    private static ImportState LoadState(string path)
    {
        if (!File.Exists(path))
        {
            return new ImportState();
        }

        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<ImportState>(json) ?? new ImportState();
    }

    private static void SaveState(string path, ImportState state)
    {
        var json = JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true });
        AtomicFileWriter.WriteAllText(path, json);
    }

    private sealed class ImportState
    {
        public Dictionary<string, ProcessedFileState> ProcessedFiles { get; set; } = [];
    }

    private sealed class ProcessedFileState
    {
        public string Fingerprint { get; set; } = string.Empty;
        public DateTime ProcessedAtUtc { get; set; }
    }

    private sealed record ImportResult(int AggregateRows);
}
