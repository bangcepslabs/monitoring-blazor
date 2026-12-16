namespace Monitoring.Blazor.Services;

public sealed class OllamaAnalysisWorker(
    OllamaAnalysisQueue queue,
    OllamaClient client,
    OllamaAnalysisStore store,
    ILogger<OllamaAnalysisWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            OllamaAnalyzeRequest request;
            try
            {
                request = await queue.ReadAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                var prompt = OllamaAnalysisEndpointExtensions.BuildEffectiveOllamaPrompt(request.Prompt, request.UserQuestion);
                var response = await client.GenerateAsync(prompt, request.SystemPrompt, stoppingToken);
                if (string.Equals(response.Trim(), "Ollama is disabled in configuration.", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                await store.SaveAsync(new OllamaAnalysisEntry
                {
                    TimestampUtc = DateTime.UtcNow,
                    Source = request.Source ?? "manual",
                    LogDate = request.LogDate,
                    TotalRows = request.TotalRows ?? 0,
                    Status5xxCount = request.Status5xxCount ?? 0,
                    Status5xxRatio = request.Status5xxRatio ?? 0,
                    Prompt = request.Prompt,
                    Response = response
                }, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogWarning(
                    "Queued Ollama analysis failed ({ErrorType}).",
                    exception.GetType().Name);
            }
        }
    }
}
