using Microsoft.EntityFrameworkCore;

namespace Monitoring.Blazor.Services;

public static class AlertEndpointExtensions
{
    public static WebApplication MapAlertEndpoints(this WebApplication app)
    {
        app.MapGet("/api/alerts/history", async (string? hostname, int? take, IDbContextFactory<MonitoringDbContext> dbFactory) =>
        {
            var limit = take is null or <= 0 ? 200 : Math.Min(take.Value, 1000);

            await using var db = await dbFactory.CreateDbContextAsync();
            var query = db.AlertEvents.AsQueryable();
            if (!string.IsNullOrWhiteSpace(hostname))
            {
                query = query.Where(x => x.Hostname == hostname);
            }

            var data = await query
                .OrderByDescending(x => x.TimestampUtc)
                .Take(limit)
                .ToListAsync();

            return Results.Ok(new { hostname, take = limit, data });
        });

        app.MapGet("/api/alerts/suppressions", (AlertSuppressor suppressor) =>
        {
            return Results.Ok(suppressor.List());
        });

        app.MapPost("/api/alerts/mute", async (HttpRequest request, AlertSuppressor suppressor) =>
        {
            var payload = await request.ReadFromJsonAsync<SuppressionRequest>();
            if (payload is null || string.IsNullOrWhiteSpace(payload.Hostname) || string.IsNullOrWhiteSpace(payload.Metric))
            {
                return Results.BadRequest("hostname and metric required");
            }

            var minutes = payload.Minutes <= 0 ? 60 : payload.Minutes;
            suppressor.Set(payload.Hostname, payload.Metric, DateTime.UtcNow.AddMinutes(minutes), payload.Reason ?? "mute", "mute");
            return Results.Ok();
        });

        app.MapPost("/api/alerts/ack", async (HttpRequest request, AlertSuppressor suppressor) =>
        {
            var payload = await request.ReadFromJsonAsync<SuppressionRequest>();
            if (payload is null || string.IsNullOrWhiteSpace(payload.Hostname) || string.IsNullOrWhiteSpace(payload.Metric))
            {
                return Results.BadRequest("hostname and metric required");
            }

            var minutes = payload.Minutes <= 0 ? 60 : payload.Minutes;
            suppressor.Set(payload.Hostname, payload.Metric, DateTime.UtcNow.AddMinutes(minutes), payload.Reason ?? "ack", "ack");
            return Results.Ok();
        });

        app.MapPost("/api/alerts/unmute", async (HttpRequest request, AlertSuppressor suppressor) =>
        {
            var payload = await request.ReadFromJsonAsync<SuppressionRequest>();
            if (payload is null || string.IsNullOrWhiteSpace(payload.Hostname) || string.IsNullOrWhiteSpace(payload.Metric))
            {
                return Results.BadRequest("hostname and metric required");
            }

            return suppressor.Clear(payload.Hostname, payload.Metric) ? Results.Ok() : Results.NotFound();
        });

        app.MapNotificationSettingsEndpoints();
        return app;
    }

    private sealed record SuppressionRequest(string Hostname, string Metric, int Minutes, string? Reason);
}
