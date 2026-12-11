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
            var query = db.AlertEvents.AsQueryable();
            if (!string.IsNullOrWhiteSpace(hostname))
            {
                query = query.Where(x => x.Hostname == hostname);
            }

            var data = await query
                .OrderByDescending(x => x.TimestampUtc)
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
            var payload = await ReadSuppressionRequestAsync(request, ct);
            if (payload is null || string.IsNullOrWhiteSpace(payload.Hostname) || string.IsNullOrWhiteSpace(payload.Metric))
            {
                return Results.BadRequest("hostname and metric required");
            }

            var minutes = payload.Minutes <= 0 ? 60 : payload.Minutes;
            suppressor.Set(payload.Hostname, payload.Metric, DateTime.UtcNow.AddMinutes(minutes), payload.Reason ?? "mute", "mute");
            return Results.Ok();
        });

        app.MapPost("/api/alerts/ack", async (HttpRequest request, AlertSuppressor suppressor, CancellationToken ct) =>
        {
            var payload = await ReadSuppressionRequestAsync(request, ct);
            if (payload is null || string.IsNullOrWhiteSpace(payload.Hostname) || string.IsNullOrWhiteSpace(payload.Metric))
            {
                return Results.BadRequest("hostname and metric required");
            }

            var minutes = payload.Minutes <= 0 ? 60 : payload.Minutes;
            suppressor.Set(payload.Hostname, payload.Metric, DateTime.UtcNow.AddMinutes(minutes), payload.Reason ?? "ack", "ack");
            return Results.Ok();
        });

        app.MapPost("/api/alerts/unmute", async (HttpRequest request, AlertSuppressor suppressor, CancellationToken ct) =>
        {
            var payload = await ReadSuppressionRequestAsync(request, ct);
            if (payload is null || string.IsNullOrWhiteSpace(payload.Hostname) || string.IsNullOrWhiteSpace(payload.Metric))
            {
                return Results.BadRequest("hostname and metric required");
            }

            return await suppressor.ClearAsync(payload.Hostname, payload.Metric, ct) ? Results.Ok() : Results.NotFound();
        });

        return app;
    }

    private static async Task<SuppressionRequest?> ReadSuppressionRequestAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return await request.ReadFromJsonAsync<SuppressionRequest>(cancellationToken);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private sealed record SuppressionRequest(string Hostname, string Metric, int Minutes, string? Reason);
}
