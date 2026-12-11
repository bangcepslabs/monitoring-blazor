namespace Monitoring.Blazor.Services;

public static class OperationalStatusEndpointExtensions
{
    public static WebApplication MapOperationalStatusEndpoints(this WebApplication app)
    {
        app.MapGet("/api/events/timeline", async (
            int? take,
            EventTimelineService timelineService,
            CancellationToken ct) =>
        {
            var items = await timelineService.GetRecentEventsAsync(take ?? 100, ct);
            return Results.Ok(items);
        });

        app.MapGet("/api/dependencies/status", async (
            DependencyStatusService statusService,
            CancellationToken ct) =>
        {
            var items = await statusService.GetStatusesAsync(ct);
            return Results.Ok(items);
        });

        return app;
    }
}
