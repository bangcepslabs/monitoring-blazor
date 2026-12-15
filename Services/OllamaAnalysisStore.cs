using System.Text.Json;

namespace Monitoring.Blazor.Services;

public sealed class OllamaAnalysisStore(
    IConfiguration configuration,
    RuntimeSettingsRepository runtimeSettingsRepository,
    ILogger<OllamaAnalysisStore> logger)
{
    private const string LatestFileName = "iis-analysis-latest.json";
    private readonly SemaphoreSlim _saveLock = new(1, 1);

    public async Task SaveAsync(OllamaAnalysisEntry entry, CancellationToken ct)
    {
        try
        {
            await _saveLock.WaitAsync(ct);
            try
            {
                var folder = ResolveFolder();
                Directory.CreateDirectory(folder);

                var timestamp = entry.TimestampUtc == default ? DateTime.UtcNow : entry.TimestampUtc;
                var entryToSave = entry.TimestampUtc == default
                    ? entry with { TimestampUtc = timestamp }
                    : entry;
                var datedFile = $"iis-analysis-{timestamp:yyyyMMdd-HHmmss-fffffff}-{Guid.NewGuid():N}.json";
                var latestPath = Path.Combine(folder, LatestFileName);
                var datedPath = Path.Combine(folder, datedFile);

                var json = JsonSerializer.Serialize(entryToSave, new JsonSerializerOptions { WriteIndented = true });
                await WriteAtomicallyAsync(datedPath, json, ct);
                if (ShouldReplaceLatest(latestPath, timestamp))
                {
                    await WriteAtomicallyAsync(latestPath, json, ct);
                }
            }
            finally
            {
                _saveLock.Release();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to save Ollama analysis result.");
        }
    }

    public OllamaAnalysisEntry? LoadLatest()
    {
        try
        {
            var folder = ResolveFolder();
            var latestPath = Path.Combine(folder, LatestFileName);
            if (File.Exists(latestPath))
            {
                var json = File.ReadAllText(latestPath);
                var entry = JsonSerializer.Deserialize<OllamaAnalysisEntry>(json);
                if (entry is not null && !IsIgnorableResponse(entry.Response))
                {
                    return entry;
                }
            }

            if (!Directory.Exists(folder))
            {
                return null;
            }

            var latestFile = EnumerateHistoryFiles(folder)
                .OrderByDescending(x => x.LastWriteTimeUtc)
                .FirstOrDefault(file =>
                {
                    try
                    {
                        var content = File.ReadAllText(file.FullName);
                        var entry = JsonSerializer.Deserialize<OllamaAnalysisEntry>(content);
                        return entry is not null && !IsIgnorableResponse(entry.Response);
                    }
                    catch
                    {
                        return false;
                    }
                });

            if (latestFile is null)
            {
                return null;
            }

            var fallbackJson = File.ReadAllText(latestFile.FullName);
            return JsonSerializer.Deserialize<OllamaAnalysisEntry>(fallbackJson);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to load Ollama analysis result.");
            return null;
        }
    }

    public IReadOnlyList<OllamaAnalysisEntry> LoadRecent(int take = 10)
    {
        try
        {
            take = Math.Clamp(take, 1, 50);
            var folder = ResolveFolder();
            if (!Directory.Exists(folder))
            {
                return [];
            }

            var recent = new List<OllamaAnalysisEntry>(take);
            foreach (var file in EnumerateHistoryFiles(folder).OrderByDescending(x => x.LastWriteTimeUtc))
            {
                try
                {
                    var json = File.ReadAllText(file.FullName);
                    var entry = JsonSerializer.Deserialize<OllamaAnalysisEntry>(json);
                    if (entry is not null && !IsIgnorableResponse(entry.Response))
                    {
                        recent.Add(entry);
                        if (recent.Count == take)
                        {
                            break;
                        }
                    }
                }
                catch
                {
                    // Skip malformed history entries and continue to older results.
                }
            }

            return recent;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to load recent Ollama analysis results.");
            return [];
        }
    }

    private static bool IsIgnorableResponse(string? response)
    {
        if (string.IsNullOrWhiteSpace(response))
        {
            return true;
        }

        var trimmed = response.Trim();
        if (trimmed.Length <= 20)
        {
            return trimmed.Equals("ok", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.Equals("okay", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.Equals("알겠습니다", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.Equals("이해했습니다", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.Equals("좋습니다", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.Equals("Ollama is disabled in configuration.", StringComparison.OrdinalIgnoreCase);
        }

        return trimmed.Equals("Ollama is disabled in configuration.", StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<FileInfo> EnumerateHistoryFiles(string folder) =>
        new DirectoryInfo(folder)
            .EnumerateFiles("iis-analysis-*.json", SearchOption.TopDirectoryOnly)
            .Where(file => !string.Equals(file.Name, LatestFileName, StringComparison.OrdinalIgnoreCase));

    private static bool ShouldReplaceLatest(string latestPath, DateTime candidateTimestamp)
    {
        if (!File.Exists(latestPath))
        {
            return true;
        }

        try
        {
            var existing = JsonSerializer.Deserialize<OllamaAnalysisEntry>(File.ReadAllText(latestPath));
            return existing is null || existing.TimestampUtc <= candidateTimestamp;
        }
        catch
        {
            return true;
        }
    }

    private static async Task WriteAtomicallyAsync(string path, string contents, CancellationToken ct)
    {
        await AtomicFileWriter.WriteAllTextAsync(path, contents, ct);
    }

    private string ResolveFolder()
    {
        var fallback = configuration.GetSection("Monitoring:Ollama").Get<OllamaRuntimeSettings>() ?? new OllamaRuntimeSettings();
        var settings = runtimeSettingsRepository.LoadOllama(fallback);
        var analysisFolder = settings.AnalysisOutputFolder;
        if (!string.IsNullOrWhiteSpace(analysisFolder))
        {
            return analysisFolder;
        }

        var exportFolder = configuration.GetValue<string>("Monitoring:LogExport:OutputFolder");
        if (!string.IsNullOrWhiteSpace(exportFolder))
        {
            return exportFolder;
        }

        return AppContext.BaseDirectory;
    }
}

public sealed record OllamaAnalysisEntry
{
    public DateTime TimestampUtc { get; init; }
    public string Source { get; init; } = "auto";
    public DateOnly? LogDate { get; init; }
    public long TotalRows { get; init; }
    public long Status5xxCount { get; init; }
    public double Status5xxRatio { get; init; }
    public List<CountItem>? TopStatusCodes { get; init; }
    public List<CountItem>? Top5xxUris { get; init; }
    public string Prompt { get; init; } = string.Empty;
    public string Response { get; init; } = string.Empty;
}

public sealed record CountItem(string Key, long Count);
