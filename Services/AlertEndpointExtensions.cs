using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Monitoring.Blazor.Services;

public static class AlertEndpointExtensions
{
    public static WebApplication MapAlertEndpoints(this WebApplication app)
    {
        app.MapGet("/api/alerts/history", async (string? hostname, int? take, IDbContextFactory<MonitoringDbContext> dbFactory, CancellationToken ct) =>
        {
            var limit = take is null or <= 0 ? 200 : Math.Min(take.Value, 1000);

            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var query = db.AlertEvents.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(hostname))
            {
                query = query.Where(x => x.Hostname == hostname);
            }

            var data = await query
                .OrderByDescending(x => x.TimestampUtc)
                .ThenByDescending(x => x.Id)
                .Take(limit)
                .ToListAsync(ct);

            return Results.Ok(new { hostname, take = limit, data });
        });

        app.MapGet("/api/alerts/suppressions", (AlertSuppressor suppressor) =>
        {
            return Results.Ok(suppressor.List());
        });

        app.MapAlertMutationEndpoints();

        app.MapNotificationSettingsEndpoints();
        return app;
    }

    internal static WebApplication MapAlertMutationEndpoints(this WebApplication app)
    {
        app.MapPost("/api/alerts/mute", async (HttpRequest request, AlertSuppressor suppressor, CancellationToken ct) =>
        {
            var payload = await request.ReadJsonOrNullAsync<SuppressionRequest>();
            if (payload is null || string.IsNullOrWhiteSpace(payload.Hostname) || string.IsNullOrWhiteSpace(payload.Metric) ||
                payload.Hostname.Length > 200 || payload.Metric.Length > 200 || (payload.Reason?.Length ?? 4) > 500)
            {
                return Results.BadRequest("hostname, metric, or reason is invalid");
            }

            var minutes = payload.Minutes <= 0 ? 60 : Math.Min(payload.Minutes, 525_600);
            return suppressor.Set(payload.Hostname, payload.Metric, DateTime.UtcNow.AddMinutes(minutes), payload.Reason ?? "mute", "mute")
                ? Results.Ok()
                : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }).WithMetadata(new RequestSizeLimitAttribute(ApiRequestBodyLimits.SmallJsonMaxBytes));

        app.MapPost("/api/alerts/ack", async (HttpRequest request, AlertSuppressor suppressor, CancellationToken ct) =>
        {
            var payload = await request.ReadJsonOrNullAsync<SuppressionRequest>();
            if (payload is null || string.IsNullOrWhiteSpace(payload.Hostname) || string.IsNullOrWhiteSpace(payload.Metric) ||
                payload.Hostname.Length > 200 || payload.Metric.Length > 200 || (payload.Reason?.Length ?? 3) > 500)
            {
                return Results.BadRequest("hostname, metric, or reason is invalid");
            }

            var minutes = payload.Minutes <= 0 ? 60 : Math.Min(payload.Minutes, 525_600);
            return suppressor.Set(payload.Hostname, payload.Metric, DateTime.UtcNow.AddMinutes(minutes), payload.Reason ?? "ack", "ack")
                ? Results.Ok()
                : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }).WithMetadata(new RequestSizeLimitAttribute(ApiRequestBodyLimits.SmallJsonMaxBytes));

        app.MapPost("/api/alerts/unmute", async (HttpRequest request, AlertSuppressor suppressor, CancellationToken ct) =>
        {
            var payload = await request.ReadJsonOrNullAsync<SuppressionRequest>();
            if (payload is null || string.IsNullOrWhiteSpace(payload.Hostname) || string.IsNullOrWhiteSpace(payload.Metric))
            {
                return Results.BadRequest("hostname and metric required");
            }

            return await suppressor.ClearAsync(payload.Hostname, payload.Metric, ct) ? Results.Ok() : Results.NotFound();
        }).WithMetadata(new RequestSizeLimitAttribute(ApiRequestBodyLimits.SmallJsonMaxBytes));

        return app;
    }

    private sealed record SuppressionRequest(string Hostname, string Metric, int Minutes, string? Reason);
}
