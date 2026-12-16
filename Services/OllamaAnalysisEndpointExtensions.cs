using Microsoft.AspNetCore.Mvc;

namespace Monitoring.Blazor.Services;

public static class OllamaAnalysisEndpointExtensions
{
    public static WebApplication MapOllamaAnalysisEndpoints(this WebApplication app)
    {
        app.MapPost("/api/ollama/analyze", async (HttpRequest request, OllamaClient client, OllamaAnalysisStore store, CancellationToken ct) =>
        {
            var payload = await request.ReadJsonOrNullAsync<OllamaAnalyzeRequest>();
            if (payload is null || string.IsNullOrWhiteSpace(payload.Prompt))
            {
                return Results.BadRequest("prompt required");
            }

            var effectivePrompt = BuildEffectiveOllamaPrompt(payload.Prompt, payload.UserQuestion);
            var response = await client.GenerateAsync(effectivePrompt, payload.SystemPrompt, ct);
            if (IsOllamaDisabledResponse(response))
            {
                return Results.Problem("Ollama is disabled in the application settings. Enable it in Settings > AI Analysis.", statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            var entry = new OllamaAnalysisEntry
            {
                TimestampUtc = DateTime.UtcNow,
                Source = payload.Source ?? "manual",
                LogDate = payload.LogDate,
                TotalRows = payload.TotalRows ?? 0,
                Status5xxCount = payload.Status5xxCount ?? 0,
                Status5xxRatio = payload.Status5xxRatio ?? 0,
                Prompt = payload.Prompt,
                Response = response
            };
            if (!IsOllamaDisabledResponse(response))
            {
                await store.SaveAsync(entry, ct);
            }
            return Results.Ok(new { response });
        }).WithMetadata(new RequestSizeLimitAttribute(ApiRequestBodyLimits.DefaultMaxBytes))
            .RequireRateLimiting("ollama");

        app.MapPost("/api/ollama/analyze-async", async (HttpRequest request, OllamaAnalysisQueue queue, CancellationToken ct) =>
        {
            var payload = await request.ReadJsonOrNullAsync<OllamaAnalyzeRequest>();
            if (payload is null || string.IsNullOrWhiteSpace(payload.Prompt))
            {
                return Results.BadRequest("prompt required");
            }

            if (!queue.TryEnqueue(payload))
            {
                return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            }

            return Results.Accepted();
        }).WithMetadata(new RequestSizeLimitAttribute(ApiRequestBodyLimits.QueuedAnalysisMaxBytes))
            .RequireRateLimiting("ollama");

        app.MapPost("/api/ollama/stream", async (HttpRequest request, OllamaClient client, OllamaAnalysisStore store, CancellationToken ct) =>
        {
            var payload = await request.ReadJsonOrNullAsync<OllamaAnalyzeRequest>();
            if (payload is null || string.IsNullOrWhiteSpace(payload.Prompt))
            {
                return Results.BadRequest("prompt required");
            }

            return Results.Stream(async stream =>
            {
                var builder = new System.Text.StringBuilder();
                try
                {
                    var effectivePrompt = BuildEffectiveOllamaPrompt(payload.Prompt, payload.UserQuestion);
                    await foreach (var chunk in client.StreamAsync(effectivePrompt, payload.SystemPrompt, ct))
                    {
                        builder.Append(chunk);
                        var bytes = System.Text.Encoding.UTF8.GetBytes(chunk);
                        await stream.WriteAsync(bytes, ct);
                        await stream.FlushAsync(ct);
                    }

                    var entry = new OllamaAnalysisEntry
                    {
                        TimestampUtc = DateTime.UtcNow,
                        Source = payload.Source ?? "manual",
                        LogDate = payload.LogDate,
                        TotalRows = payload.TotalRows ?? 0,
                        Status5xxCount = payload.Status5xxCount ?? 0,
                        Status5xxRatio = payload.Status5xxRatio ?? 0,
                        Prompt = payload.Prompt,
                        Response = builder.ToString()
                    };
                    if (!IsOllamaDisabledResponse(entry.Response))
                    {
                        await store.SaveAsync(entry, CancellationToken.None);
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    app.Logger.LogWarning(
                        "Ollama streaming analysis failed ({ErrorType}).",
                        exception.GetType().Name);
                    var bytes = System.Text.Encoding.UTF8.GetBytes(OllamaAnalysisFeedback.StreamFailure);
                    await stream.WriteAsync(bytes, ct);
                    await stream.FlushAsync(ct);
                }
            }, "text/plain; charset=utf-8");
        }).WithMetadata(new RequestSizeLimitAttribute(ApiRequestBodyLimits.DefaultMaxBytes))
            .RequireRateLimiting("ollama");

        app.MapGet("/api/ollama/latest", (OllamaAnalysisStore store) =>
        {
            var latest = store.LoadLatest();
            return latest is null
                ? Results.Text("null", "application/json")
                : Results.Json(latest);
        });

        app.MapGet("/api/ollama/history", (OllamaAnalysisStore store, int? take) =>
        {
            var items = store.LoadRecent(Math.Clamp(take ?? 10, 1, 50));
            return Results.Ok(items);
        });
        return app;
    }

    static bool IsOllamaDisabledResponse(string? response)
    {
        return string.Equals(response?.Trim(), "Ollama is disabled in configuration.", StringComparison.OrdinalIgnoreCase);
    }

    internal static string BuildEffectiveOllamaPrompt(string prompt, string? userQuestion)
    {
        if (string.IsNullOrWhiteSpace(userQuestion))
        {
            return prompt;
        }

        return string.Concat(
            prompt,
            "\n\n[추가 질문]\n",
            userQuestion.Trim(),
            "\n\n[추가 질문 응답 지침]\n",
            "위 질문에 대해 JSON 근거를 사용해 반드시 별도 문단으로 직접 답하라. ",
            "질문과 무관한 기본 요약만 반복하지 마라. ",
            "질문에 포함된 IP, URL, 차단 여부를 우선 검토하고 마지막에 결론을 명확히 추가하라.");
    }

}

public static class OllamaAnalysisFeedback
{
    public const string StreamFailure = "AI analysis failed. Check the service settings and connection, then try again.";
    public const string ConnectionFailure = "Cannot reach Ollama. Check the configured URL and service status.";
}
