using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Monitoring.Blazor.Services;

public sealed class ApiMetricsMiddleware(
    RequestDelegate next,
    ApiMetricsState metrics,
    ILogger<ApiMetricsMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (!context.Request.Path.StartsWithSegments("/api"))
        {
            await next(context);
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        var metricPath = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "/api/_unmatched";
        context.Response.OnStarting(() =>
        {
            context.Response.Headers["Server-Timing"] = $"app;dur={stopwatch.Elapsed.TotalMilliseconds:0.0}";
            return Task.CompletedTask;
        });

        var statusCode = context.Response.StatusCode;
        try
        {
            await next(context);
            statusCode = context.Response.StatusCode;
        }
        catch
        {
            statusCode = StatusCodes.Status500InternalServerError;
            throw;
        }
        finally
        {
            stopwatch.Stop();
            var elapsedMs = stopwatch.Elapsed.TotalMilliseconds;
            if (statusCode >= StatusCodes.Status500InternalServerError)
            {
                logger.LogError(
                    "API request {Method} {Path} completed with {StatusCode} in {ElapsedMs} ms. TraceId={TraceId}",
                    context.Request.Method,
                    metricPath,
                    statusCode,
                    elapsedMs,
                    context.TraceIdentifier);
            }
            else
            {
                logger.LogDebug(
                    "API request {Method} {Path} completed with {StatusCode} in {ElapsedMs} ms. TraceId={TraceId}",
                    context.Request.Method,
                    metricPath,
                    statusCode,
                    elapsedMs,
                    context.TraceIdentifier);
            }

            metrics.Record(metricPath, statusCode, elapsedMs);
        }
    }
}
