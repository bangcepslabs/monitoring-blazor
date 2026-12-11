namespace Monitoring.Blazor.Services;

public static class MonitoringAgentEndpointExtensions
{
    public static WebApplication MapMonitoringAgentEndpoints(this WebApplication app)
    {
        app.MapGet("/api/monitor/all", (MonitorStateService state) =>
        {
            var data = state.GetSnapshot(TimeSpan.FromSeconds(15));
            return Results.Ok(data);
        }).RequireAuthorization();

        app.MapPost("/api/monitor/client-message", async (HttpRequest request, MonitorStateService state) =>
        {
            using var reader = new StreamReader(request.Body);
            var json = await reader.ReadToEndAsync();
            if (string.IsNullOrWhiteSpace(json))
            {
                return Results.BadRequest("Empty payload.");
            }

            return state.TryUpdateClientFromJson(json)
                ? Results.Ok()
                : Results.BadRequest("Invalid payload.");
        }).AllowAnonymous().RequireRateLimiting("ingest");

        app.MapPost("/api/monitor/trigger-refresh", (MonitorStateService state) => CreateRefreshResponse(state))
            .RequireAuthorization();
        app.MapPost("/trigger-refresh", (MonitorStateService state) => CreateRefreshResponse(state))
            .RequireAuthorization();

        return app;
    }

    private static IResult CreateRefreshResponse(MonitorStateService state)
    {
        var data = state.GetSnapshot(TimeSpan.FromSeconds(15)).Select(x => x.Info).ToList();
        return Results.Ok(new { data });
    }
}
