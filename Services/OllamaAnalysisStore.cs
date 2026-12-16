using System.Text.Json;

namespace Monitoring.Blazor.Services;

public sealed class OllamaAnalysisStore(
    IConfiguration configuration,
    RuntimeSettingsRepository runtimeSettingsRepository,
    ILogger<OllamaAnalysisStore> logger)
{
    private const string LatestFileName = "iis-analysis-latest.json";
    private const int MaximumHistoryFileCount = 50;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly SemaphoreSlim _storeGate = new(1, 1);

    public async Task SaveAsync(OllamaAnalysisEntry entry, CancellationToken ct)
    {
        try
        {
            await _storeGate.WaitAsync(ct);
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

                await WriteAtomicallyAsync(datedPath, entryToSave, ct);
                if (ShouldReplaceLatest(latestPath, timestamp))
                {
                    await WriteAtomicallyAsync(latestPath, entryToSave, ct);
                }

                PruneHistoryFiles(folder);
            }
            finally
            {
                _storeGate.Release();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning("Failed to save Ollama analysis result ({ErrorType}).", ex.GetType().Name);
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
                using var stream = File.OpenRead(latestPath);
                var entry = JsonSerializer.Deserialize<OllamaAnalysisEntry>(stream);
                if (entry is not null && !IsIgnorableResponse(entry.Response))
                {
                    return entry;
                }
            }

            return LoadRecent(1).FirstOrDefault();
        }
        catch (Exception ex)
        {
            logger.LogWarning("Failed to load Ollama analysis result ({ErrorType}).", ex.GetType().Name);
            return null;
        }
    }

    public IReadOnlyList<OllamaAnalysisEntry> LoadRecent(int take = 10)
        => LoadRecentCore(take);

    private IReadOnlyList<OllamaAnalysisEntry> LoadRecentCore(int take)
    {
        try
        {
            take = Math.Clamp(take, 1, MaximumHistoryFileCount);
            var folder = ResolveFolder();
            if (!Directory.Exists(folder))
            {
                return [];
            }

            var recent = new List<(DateTime LastWriteUtc, OllamaAnalysisEntry Entry)>(take);
            var inspectedPaths = new HashSet<string>(StringComparer.Ordinal);
            var candidateLimit = take;
            while (true)
            {
                var candidates = GetNewestHistoryFiles(folder, candidateLimit, out var totalFileCount);
                foreach (var file in candidates)
                {
                    if (!inspectedPaths.Add(file.FullName))
                    {
                        continue;
                    }

                    try
                    {
                        using var stream = file.OpenRead();
                        var entry = JsonSerializer.Deserialize<OllamaAnalysisEntry>(stream);
                        if (entry is not null && !IsIgnorableResponse(entry.Response))
                        {
                            recent.Add((file.LastWriteTimeUtc, entry));
                            if (recent.Count == take)
                            {
                                return recent
                                    .OrderByDescending(item => item.LastWriteUtc)
                                    .Select(item => item.Entry)
                                    .ToArray();
                            }
                        }
                    }
                    catch
                    {
                        // Skip malformed history entries and continue to older results.
                    }
                }

                if (candidates.Count >= totalFileCount)
                {
                    break;
                }

                candidateLimit = candidateLimit > totalFileCount / 2
                    ? totalFileCount
                    : candidateLimit * 2;
            }

            return recent
                .OrderByDescending(item => item.LastWriteUtc)
                .Select(item => item.Entry)
                .ToArray();
        }
        catch (Exception ex)
        {
            logger.LogWarning("Failed to load recent Ollama analysis results ({ErrorType}).", ex.GetType().Name);
            return [];
        }
    }

    public void PruneHistory()
    {
        _storeGate.Wait();
        try
        {
            PruneHistoryFiles(ResolveFolder());
        }
        catch (Exception exception)
        {
            logger.LogWarning("Ollama analysis history retention failed ({ErrorType}).", exception.GetType().Name);
        }
        finally
        {
            _storeGate.Release();
        }
    }

    private void PruneHistoryFiles(string folder)
    {
        try
        {
            if (!Directory.Exists(folder))
            {
                return;
            }

            var retainedFiles = GetNewestHistoryFiles(folder, MaximumHistoryFileCount, out var totalFileCount);
            if (totalFileCount <= MaximumHistoryFileCount)
            {
                return;
            }

            var retainedPaths = retainedFiles
                .Select(file => file.FullName)
                .ToHashSet(StringComparer.Ordinal);
            var deletedCount = 0;
            var failedCount = 0;
            foreach (var file in EnumerateHistoryFiles(folder))
            {
                if (retainedPaths.Contains(file.FullName))
                {
                    continue;
                }

                try
                {
                    file.Delete();
                    deletedCount++;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    failedCount++;
                }
            }

            if (deletedCount > 0)
            {
                logger.LogInformation("Pruned {DeletedCount} old Ollama analysis history files.", deletedCount);
            }

            if (failedCount > 0)
            {
                logger.LogWarning("Could not prune {FailedCount} old Ollama analysis history files.", failedCount);
            }
        }
        catch (Exception exception)
        {
            logger.LogWarning("Ollama analysis history retention failed ({ErrorType}).", exception.GetType().Name);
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

    private static List<FileInfo> GetNewestHistoryFiles(string folder, int maximumCount, out int totalFileCount)
    {
        var candidates = new PriorityQueue<FileInfo, DateTime>();
        totalFileCount = 0;
        foreach (var file in EnumerateHistoryFiles(folder))
        {
            totalFileCount++;
            var lastWriteUtc = file.LastWriteTimeUtc;
            if (candidates.Count < maximumCount)
            {
                candidates.Enqueue(file, lastWriteUtc);
            }
            else if (candidates.TryPeek(out _, out var oldestPriority) && lastWriteUtc > oldestPriority)
            {
                candidates.Dequeue();
                candidates.Enqueue(file, lastWriteUtc);
            }
        }

        return candidates.UnorderedItems
            .OrderByDescending(item => item.Priority)
            .Select(item => item.Element)
            .ToList();
    }

    private static bool ShouldReplaceLatest(string latestPath, DateTime candidateTimestamp)
    {
        if (!File.Exists(latestPath))
        {
            return true;
        }

        try
        {
            using var stream = File.OpenRead(latestPath);
            var existing = JsonSerializer.Deserialize<OllamaAnalysisEntry>(stream);
            return existing is null || existing.TimestampUtc <= candidateTimestamp;
        }
        catch
        {
            return true;
        }
    }

    private static Task WriteAtomicallyAsync(string path, OllamaAnalysisEntry entry, CancellationToken ct) =>
        AtomicFileWriter.WriteAsync(
            path,
            (stream, cancellationToken) => JsonSerializer.SerializeAsync(stream, entry, JsonOptions, cancellationToken),
            ct);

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
